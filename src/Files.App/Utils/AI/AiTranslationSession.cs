// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Translates the names and summarizes the folders of one item list, one request at a time per chain.
	/// </summary>
	internal sealed class AiTranslationSession
	{
		private const int BatchSize = 20;
		private const int MaxChildren = 50;

		// The progress event follows the writes, but not more often than this.
		private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

		private readonly IReadOnlyList<ListedItem> _items;
		private readonly IAiClient _translationClient;
		private readonly IAiClient? _summaryClient;
		private readonly IAiTranslationCache _cache;
		private readonly string _language;
		private readonly Func<bool> _isCurrent;

		private CancellationTokenSource? _translationCts;
		private CancellationTokenSource? _summaryCts;

		public AiTranslationSession(IReadOnlyList<ListedItem> items, IAiClient translationClient, IAiClient? summaryClient, IAiTranslationCache cache, string language, Func<bool> isCurrent)
		{
			_items = items;
			_translationClient = translationClient;
			_summaryClient = summaryClient;
			_cache = cache;
			_language = language;
			_isCurrent = isCurrent;
		}

		/// <summary>
		/// Gets a value that indicates whether a translation or a summary run is in progress.
		/// </summary>
		public bool IsRunning
			=> Volatile.Read(ref _translationCts) is not null || Volatile.Read(ref _summaryCts) is not null;

		/// <summary>
		/// Gets a value that indicates whether the session summarizes folders and files.
		/// </summary>
		public bool CanSummarize => _summaryClient is not null;

		/// <summary>
		/// Gets the number of items that have a translated name.
		/// </summary>
		public int Done { get; private set; }

		/// <summary>
		/// Gets the number of items in the session.
		/// </summary>
		public int Total { get; private set; }

		/// <summary>
		/// Occurs after every written translation.
		/// </summary>
		public event EventHandler? ProgressChanged;

		/// <summary>
		/// Translates and summarizes the items that have no value yet, one batch at a time per chain.
		/// </summary>
		/// <param name="cancellationToken">The token to cancel the run.</param>
		public async Task StartAsync(CancellationToken cancellationToken = default)
		{
			// A run in progress keeps the session, so that a second run returns without starting.
			if (Volatile.Read(ref _translationCts) is not null || Volatile.Read(ref _summaryCts) is not null)
				return;

			using var translationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			using var summaryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

			// The run that owns the request sources keeps them, so that a second run returns without starting.
			if (Interlocked.CompareExchange(ref _translationCts, translationCts, null) is not null)
				return;

			if (Interlocked.CompareExchange(ref _summaryCts, summaryCts, null) is not null)
			{
				Interlocked.CompareExchange(ref _translationCts, null, translationCts);
				return;
			}

			Total = _items.Count;

			try
			{
				FillFromCache();
				Done = CountTranslated();

				// The chains read folders, send requests and write back item properties, so they must not run on the caller's thread.
				await Task.Run(() => RunChainsAsync(translationCts.Token, summaryCts.Token)).ConfigureAwait(false);
			}
			finally
			{
				Interlocked.CompareExchange(ref _translationCts, null, translationCts);
				Interlocked.CompareExchange(ref _summaryCts, null, summaryCts);
				await _cache.SaveAsync();
			}
		}

		/// <summary>
		/// Cancels the requests that are in flight, keeping the results that already arrived.
		/// </summary>
		public void Stop()
		{
			Cancel(Volatile.Read(ref _translationCts));
			Cancel(Volatile.Read(ref _summaryCts));

			static void Cancel(CancellationTokenSource? cts)
			{
				try
				{
					cts?.Cancel();
				}
				catch (ObjectDisposedException)
				{
					// The run finished and disposed its token source first.
				}
			}
		}

		/// <summary>
		/// Generates the summary of the given files, one request at a time.
		/// </summary>
		/// <param name="files">The files to summarize.</param>
		/// <param name="cancellationToken">The token to cancel the summaries.</param>
		public async Task SummarizeFilesAsync(IReadOnlyList<ListedItem> files, CancellationToken cancellationToken = default)
		{
			if (_summaryClient is null)
				return;

			// One request at a time, so a translation run keeps the session until it ends.
			if (Volatile.Read(ref _translationCts) is not null)
				return;

			using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

			// The run that owns the request source keeps it, so a second run returns without starting.
			if (Interlocked.CompareExchange(ref _summaryCts, cts, null) is not null)
				return;

			try
			{
				// Reading file heads, sending requests and writing back item properties must not run on the caller's thread.
				await Task.Run(() => SummarizeAsync(files, cts.Token)).ConfigureAwait(false);
			}
			finally
			{
				Interlocked.CompareExchange(ref _summaryCts, null, cts);
				await _cache.SaveAsync();
			}
		}

		// The two chains write different properties, so they run side by side and each one sends its requests one at a time.
		private async Task RunChainsAsync(CancellationToken translationToken, CancellationToken summaryToken)
		{
			await Task.WhenAll(
				RunTranslationChainAsync(translationToken),
				RunSummaryChainAsync(summaryToken));
		}

		private async Task RunTranslationChainAsync(CancellationToken cancellationToken)
		{
			var progress = new ProgressThrottle(ProgressInterval, RaiseProgress);

			try
			{
				foreach (var batch in _items.Where(NeedsTranslation).Chunk(GetBatchSize(_translationClient)))
				{
					if (cancellationToken.IsCancellationRequested)
						break;

					if (!IsCurrent())
						break;

					if (!await TranslateBatchAsync(batch, cancellationToken, progress))
						break;
				}
			}
			finally
			{
				// A chain that ends or stops still reports the count it reached.
				progress.Flush();
			}
		}

		private async Task RunSummaryChainAsync(CancellationToken cancellationToken)
		{
			if (_summaryClient is null)
				return;

			foreach (var batch in _items.Where(NeedsSummary).Chunk(GetBatchSize(_summaryClient)))
			{
				if (cancellationToken.IsCancellationRequested)
					break;

				if (!IsCurrent())
					break;

				if (!await SummarizeBatchAsync(batch, cancellationToken))
					break;
			}
		}

		private async Task SummarizeAsync(IReadOnlyList<ListedItem> files, CancellationToken cancellationToken)
		{
			foreach (var file in files)
			{
				if (cancellationToken.IsCancellationRequested)
					break;

				if (!IsCurrent())
					break;

				file.IsAiSummaryPending = true;

				try
				{
					await SummarizeFileAsync(file, cancellationToken);
				}
				catch (Exception) when (cancellationToken.IsCancellationRequested)
				{
					break;
				}
				catch (Exception ex)
				{
					App.Logger?.LogWarning(ex, "The AI request for the summary of '{ItemPath}' failed.", file.ItemPath);
					file.AiSummaryError = GetErrorMessage(ex);
				}
				finally
				{
					file.IsAiSummaryPending = false;
				}
			}
		}

		private async Task<bool> TranslateBatchAsync(IReadOnlyList<ListedItem> batch, CancellationToken cancellationToken, ProgressThrottle progress)
		{
			var names = batch.Select(item => item.ItemNameRaw ?? string.Empty).ToArray();
			var written = new bool[batch.Count];

			try
			{
				await foreach (var reply in _translationClient.TranslateNamesStreamingAsync(names, _language, cancellationToken))
				{
					// The list can be replaced while the reply is in flight, so an item must not be written after the run stopped.
					if (cancellationToken.IsCancellationRequested || !IsCurrent())
						return false;

					if (!IsIndexOf(reply.Index, batch.Count))
						continue;

					// A name the reply leaves empty stays untranslated and reports why.
					if (string.IsNullOrEmpty(reply.Text))
						continue;

					var item = batch[reply.Index];

					// An item that already holds a translation is not counted again.
					bool isNew = string.IsNullOrEmpty(item.TranslatedName);

					item.TranslatedName = reply.Text;
					item.TranslatedNameError = null;
					CacheTranslation(item, reply.Text);
					written[reply.Index] = true;

					if (isNew)
						Done++;

					progress.Report();
				}
			}
			catch (Exception) when (cancellationToken.IsCancellationRequested)
			{
				// The session was stopped; the results that already arrived stay.
				return false;
			}
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The AI translation request for {Count} items failed.", batch.Count);
				MarkTranslationsNotWritten(batch, written, GetErrorMessage(ex));

				return true;
			}

			if (cancellationToken.IsCancellationRequested || !IsCurrent())
				return false;

			// A reply that ends without a translation for every name leaves the rest untranslated and reports why.
			MarkTranslationsNotWritten(batch, written, Strings.AiReplyMissingItem.GetLocalizedResource());

			return true;
		}

		private async Task<bool> SummarizeBatchAsync(IReadOnlyList<ListedItem> folders, CancellationToken cancellationToken)
		{
			var descriptors = folders
				.Select(folder => new AiFolderDescriptor(folder.ItemNameRaw ?? string.Empty, GetChildNames(folder.ItemPath)))
				.ToArray();
			var written = new bool[folders.Count];

			try
			{
				await foreach (var reply in _summaryClient!.SummarizeFoldersStreamingAsync(descriptors, _language, cancellationToken))
				{
					if (cancellationToken.IsCancellationRequested || !IsCurrent())
						return false;

					if (!IsIndexOf(reply.Index, folders.Count))
						continue;

					// A summary the reply leaves empty stays blank instead of showing an error.
					if (string.IsNullOrEmpty(reply.Text))
						continue;

					var folder = folders[reply.Index];
					folder.AiSummary = reply.Text;
					folder.AiSummaryError = null;
					CacheSummary(folder, reply.Text);
					written[reply.Index] = true;
				}
			}
			catch (Exception) when (cancellationToken.IsCancellationRequested)
			{
				return false;
			}
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The AI summary request for {Count} folders failed.", folders.Count);
				MarkSummariesNotWritten(folders, written, GetErrorMessage(ex));

				return true;
			}

			if (cancellationToken.IsCancellationRequested || !IsCurrent())
				return false;

			// A folder the reply leaves out keeps a blank summary and loses an earlier failure.
			ClearSummariesNotWritten(folders, written);

			return true;
		}

		private static void MarkTranslationsNotWritten(IReadOnlyList<ListedItem> batch, bool[] written, string message)
		{
			for (int index = 0; index < batch.Count; index++)
				if (!written[index])
					batch[index].TranslatedNameError = message;
		}

		private static void MarkSummariesNotWritten(IReadOnlyList<ListedItem> folders, bool[] written, string message)
		{
			for (int index = 0; index < folders.Count; index++)
				if (!written[index])
					folders[index].AiSummaryError = message;
		}

		private static void ClearSummariesNotWritten(IReadOnlyList<ListedItem> folders, bool[] written)
		{
			for (int index = 0; index < folders.Count; index++)
				if (!written[index])
					folders[index].AiSummaryError = null;
		}

		// A reply that names an item the request did not carry cannot be written back.
		private static bool IsIndexOf(int index, int count)
		{
			if (index >= 0 && index < count)
				return true;

			App.Logger?.LogWarning("The AI reply held an item for index {Index} of a batch of {Count} items.", index, count);

			return false;
		}

		private void RaiseProgress()
			=> ProgressChanged?.Invoke(this, EventArgs.Empty);

		// The target that started the run is gone, so neither chain may write to it anymore.
		private bool IsCurrent()
		{
			if (_isCurrent())
				return true;

			Stop();

			return false;
		}

		private static string GetErrorMessage(Exception exception)
			=> exception is not AiClientException clientException
				? Strings.AiRequestFailed.GetLocalizedResource()
				: clientException.Kind switch
				{
					AiFailureKind.Unauthorized => Strings.AiRequestUnauthorized.GetLocalizedResource(),
					AiFailureKind.RateLimited => Strings.AiRequestRateLimited.GetLocalizedResource(),
					AiFailureKind.Expired => Strings.AiBuiltInExpired.GetLocalizedResource(),
					AiFailureKind.ReplyMismatch => Strings.AiReplyMismatch.GetLocalizedResource(),
					_ => Strings.AiRequestFailed.GetLocalizedResource(),
				};

		private async Task SummarizeFileAsync(ListedItem file, CancellationToken cancellationToken)
		{
			string? path = file.ItemPath;
			string? head = !string.IsNullOrEmpty(path) && AiFileHeadReader.IsTextFile(SystemIO.Path.GetExtension(path))
				? await AiFileHeadReader.ReadHeadAsync(path, cancellationToken)
				: null;

			string summary = await _summaryClient!.SummarizeFileAsync(
				new AiFileDescriptor(file.ItemNameRaw ?? string.Empty, file.FileSize, head),
				_language,
				cancellationToken);

			// The list can be replaced while the request is in flight, so a cancelled reply must not be written back.
			if (cancellationToken.IsCancellationRequested)
				return;

			if (string.IsNullOrEmpty(summary))
				return;

			file.AiSummary = summary;
			file.AiSummaryError = null;
			CacheSummary(file, summary);
		}

		private void FillFromCache()
		{
			foreach (var item in _items)
			{
				if (string.IsNullOrEmpty(item.ItemPath))
					continue;

				if (_cache.Get(AiTranslationCache.TranslationKey(item.ItemPath, item.ItemNameRaw ?? string.Empty, _language)) is { Length: > 0 } translation)
					item.TranslatedName = translation;

				if (_cache.Get(AiTranslationCache.SummaryKey(item.ItemPath, _language, item.ItemDateModifiedReal)) is { Length: > 0 } summary)
					item.AiSummary = summary;
			}
		}

		private void CacheTranslation(ListedItem item, string translation)
		{
			// Items without a path cannot be told apart in the cache.
			if (string.IsNullOrEmpty(item.ItemPath))
				return;

			_cache.Set(AiTranslationCache.TranslationKey(item.ItemPath, item.ItemNameRaw ?? string.Empty, _language), translation);
		}

		private void CacheSummary(ListedItem item, string summary)
		{
			if (string.IsNullOrEmpty(item.ItemPath))
				return;

			_cache.Set(AiTranslationCache.SummaryKey(item.ItemPath, _language, item.ItemDateModifiedReal), summary);
		}

		private int CountTranslated()
			=> _items.Count(item => !string.IsNullOrEmpty(item.TranslatedName));

		private static bool NeedsTranslation(ListedItem item)
			=> string.IsNullOrEmpty(item.TranslatedName);

		private bool NeedsSummary(ListedItem item)
			=> CanSummarize && item.IsFolder && string.IsNullOrEmpty(item.AiSummary);

		// A service without a limit of its own still gets one item at a time, so that a batch never has no size.
		private static int GetBatchSize(IAiClient client)
			=> Math.Max(1, Math.Min(BatchSize, client.MaxBatchSize));

		private static IReadOnlyList<string> GetChildNames(string? path)
		{
			if (string.IsNullOrEmpty(path))
				return [];

			try
			{
				return SystemIO.Directory.EnumerateFileSystemEntries(path)
					.Take(MaxChildren)
					.Select(entry => SystemIO.Path.GetFileName(entry) ?? string.Empty)
					.ToArray();
			}
			// A folder that cannot be read is summarized without its children, so that no failure of one folder ends the whole chain.
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The child names of '{FolderPath}' could not be read.", path);

				return [];
			}
		}

		// Raises the progress event at most once per interval, and once more when the run ends.
		private sealed class ProgressThrottle(TimeSpan interval, Action raise)
		{
			private readonly Stopwatch _sinceRaise = Stopwatch.StartNew();
			private bool _raised;
			private bool _pending;

			public void Report()
			{
				if (_raised && _sinceRaise.Elapsed < interval)
				{
					_pending = true;
					return;
				}

				Raise();
			}

			public void Flush()
			{
				if (_pending)
					Raise();
			}

			private void Raise()
			{
				_raised = true;
				_pending = false;
				_sinceRaise.Restart();

				raise();
			}
		}
	}
}
