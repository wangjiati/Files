// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Translates the names and summarizes the folders of one item list, one request at a time per chain.
	/// A session that follows a source keeps running and takes in the items the source draws later.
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

		// Dropped once the run ended, so that the session does not keep the page it followed alive.
		private IAiItemSource? _source;

		// Both chains take in the items the source drew since the last round, so they meet here.
		private readonly object _drawnLock = new();
		private readonly HashSet<ListedItem> _drawn = new(ReferenceEqualityComparer.Instance);
		private readonly ConcurrentQueue<(ListedItem File, TaskCompletionSource Completion)> _queuedFiles = new();

		private TaskCompletionSource<bool> _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

		private CancellationTokenSource? _translationCts;
		private CancellationTokenSource? _summaryCts;

		public AiTranslationSession(IReadOnlyList<ListedItem> items, IAiClient translationClient, IAiClient? summaryClient, IAiTranslationCache cache, string language, Func<bool> isCurrent, IAiItemSource? source = null)
		{
			_items = items;
			_translationClient = translationClient;
			_summaryClient = summaryClient;
			_cache = cache;
			_language = language;
			_isCurrent = isCurrent;
			_source = source;
		}

		/// <summary>
		/// Wakes the chains of a session that follows a source, so that they read the source again.
		/// </summary>
		public void SourceChanged()
		{
			var previous = Interlocked.Exchange(ref _wake, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));

			previous.TrySetResult(true);
		}

		/// <summary>
		/// Gets a value that indicates whether a translation or a summary run is in progress.
		/// </summary>
		public bool IsRunning
			=> Volatile.Read(ref _translationCts) is not null || Volatile.Read(ref _summaryCts) is not null;

		/// <summary>
		/// Gets a value that indicates whether a translation run is in progress, as opposed to a run
		/// that only summarizes files.
		/// </summary>
		public bool IsTranslating
			=> Volatile.Read(ref _translationCts) is not null;

		/// <summary>
		/// Gets a value that indicates whether the session summarizes folders and files.
		/// </summary>
		public bool CanSummarize => _summaryClient is not null;

		/// <summary>
		/// Gets a value that indicates whether the session takes a summary of files into its queue,
		/// which it does while the translation chain of a session that follows a source runs. A chain
		/// that was stopped takes none in anymore, even while it still leaves its request.
		/// </summary>
		public bool QueuesSummaries
			=> _source is not null && Volatile.Read(ref _translationCts) is { IsCancellationRequested: false };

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
				if (_source is null)
				{
					FillFromCache();
					Done = CountTranslated();

					// The chains read folders, send requests and write back item properties, so they must not run on the caller's thread.
					await Task.Run(() => RunChainsAsync(translationCts.Token, summaryCts.Token)).ConfigureAwait(false);
				}
				else
				{
					// The source hands out its items to the chains, so a live run reads them on the thread pool as well.
					await Task.Run(() => RunLiveChainsAsync(translationCts.Token, summaryCts.Token)).ConfigureAwait(false);
				}
			}
			finally
			{
				Interlocked.CompareExchange(ref _translationCts, null, translationCts);
				Interlocked.CompareExchange(ref _summaryCts, null, summaryCts);
				await _cache.SaveAsync();

				// A call that waits in the queue of a session that ended has nobody left to answer it.
				if (_source is not null)
				{
					CompleteQueuedFiles();

					_source = null;
				}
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

			// A session that follows a source keeps its summary chain, so the files wait in the queue of that chain.
			if (QueuesSummaries)
			{
				if (files.Count == 0)
					return;

				var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

				foreach (var file in files)
					_queuedFiles.Enqueue((file, completion));

				SourceChanged();

				// A session that ended between the check and the queue leaves nobody to answer the request.
				if (Volatile.Read(ref _translationCts) is null)
					CompleteQueuedFiles();

				await completion.Task;

				return;
			}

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

		// The two chains of a session that follows a source run until the session stops, so that items drawn later are still taken in.
		private async Task RunLiveChainsAsync(CancellationToken translationToken, CancellationToken summaryToken)
		{
			await Task.WhenAll(
				RunLiveChainAsync(RunLiveTranslationChainAsync, translationToken),
				RunLiveChainAsync(RunLiveSummaryChainAsync, summaryToken));
		}

		// A chain that fails stops the session, so that the other chain stops waiting for the source instead
		// of waiting for a stop that nobody asks for. Once the session is stopped, the chains end by themselves.
		private async Task RunLiveChainAsync(Func<CancellationToken, Task> chain, CancellationToken cancellationToken)
		{
			try
			{
				await chain(cancellationToken);
			}
			catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
			{
				App.Logger?.LogWarning(ex, "A chain of the AI translation session ended early, so the session was stopped.");
				Stop();
			}
		}

		private async Task RunLiveTranslationChainAsync(CancellationToken cancellationToken)
		{
			var progress = new ProgressThrottle(ProgressInterval, RaiseProgress);

			// The count of the last round of this chain, because the summary chain may take in a new count first; -1 makes the first round report.
			int lastCount = -1;

			try
			{
				while (!cancellationToken.IsCancellationRequested)
				{
					var wake = Volatile.Read(ref _wake).Task;
					var items = _source!.GetItems();

					bool isNew = ObserveItems(items);
					bool isDoneChanged = CountDone(items);
					bool requested = false;

					// An item the cache filled has no request to report it, so the round reports once it counted.
					if (Total != lastCount || isDoneChanged)
					{
						lastCount = Total;
						RaiseProgress();
					}

					foreach (var batch in items.Where(NeedsTranslation).Chunk(GetBatchSize(_translationClient)))
					{
						if (cancellationToken.IsCancellationRequested)
							break;

						if (!IsCurrent())
							break;

						requested = true;

						if (!await TranslateBatchAsync(batch, cancellationToken, progress))
							break;
					}

					if ((isNew || requested) && !cancellationToken.IsCancellationRequested)
						await _cache.SaveAsync();

					if (!await WaitForSourceAsync(wake, cancellationToken))
						break;
				}
			}
			finally
			{
				// A chain that ends or stops still reports the count it reached.
				progress.Flush();
			}
		}

		private async Task RunLiveSummaryChainAsync(CancellationToken cancellationToken)
		{
			if (_summaryClient is null)
				return;

			while (!cancellationToken.IsCancellationRequested)
			{
				var wake = Volatile.Read(ref _wake).Task;
				var items = _source!.GetItems();

				bool isNew = ObserveItems(items);
				bool requested = false;

				foreach (var batch in items.Where(NeedsSummary).Chunk(GetBatchSize(_summaryClient)))
				{
					if (cancellationToken.IsCancellationRequested)
						break;

					if (!IsCurrent())
						break;

					requested = true;

					if (!await SummarizeBatchAsync(batch, cancellationToken))
						break;
				}

				while (_queuedFiles.TryDequeue(out var queued))
				{
					try
					{
						if (cancellationToken.IsCancellationRequested || !IsCurrent())
							break;

						requested = true;

						await SummarizeAsync(new[] { queued.File }, cancellationToken);
					}
					finally
					{
						// The files of one call share a completion, so the call ends once its last file left the queue.
						if (!IsQueued(queued.Completion))
							queued.Completion.TrySetResult();
					}
				}

				if ((isNew || requested) && !cancellationToken.IsCancellationRequested)
					await _cache.SaveAsync();

				if (!await WaitForSourceAsync(wake, cancellationToken))
					break;
			}
		}

		// Fills the items the source drew since the last round and reports whether it drew any.
		private bool ObserveItems(IReadOnlyList<ListedItem> items)
		{
			bool isNew;

			lock (_drawnLock)
			{
				isNew = false;

				foreach (var item in items)
					if (_drawn.Add(item))
					{
						FillFromCache(item);
						isNew = true;
					}

				Total = items.Count;
			}

			return isNew;
		}

		// Only the translation chain counts, because it is the one that counts as it writes.
		private bool CountDone(IReadOnlyList<ListedItem> items)
		{
			int done = items.Count(item => !string.IsNullOrEmpty(item.TranslatedName));

			bool isChanged = done != Done;

			Done = done;

			return isChanged;
		}

		// Returns false when the session was stopped while the chain waited for the source.
		private static async Task<bool> WaitForSourceAsync(Task wake, CancellationToken cancellationToken)
		{
			try
			{
				await wake.WaitAsync(cancellationToken);

				return true;
			}
			catch (OperationCanceledException)
			{
				return false;
			}
		}

		private bool IsQueued(TaskCompletionSource completion)
			=> _queuedFiles.Any(entry => ReferenceEquals(entry.Completion, completion));

		// Ends the calls that wait in the queue, so that nobody waits for a request that is not sent anymore.
		private void CompleteQueuedFiles()
		{
			while (_queuedFiles.TryDequeue(out var queued))
				queued.Completion.TrySetResult();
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
				FillFromCache(item);
		}

		private void FillFromCache(ListedItem item)
		{
			if (string.IsNullOrEmpty(item.ItemPath))
				return;

			if (_cache.Get(AiTranslationCache.TranslationKey(item.ItemPath, item.ItemNameRaw ?? string.Empty, _language)) is { Length: > 0 } translation)
				item.TranslatedName = translation;

			if (_cache.Get(AiTranslationCache.SummaryKey(item.ItemPath, _language, item.ItemDateModifiedReal)) is { Length: > 0 } summary)
				item.AiSummary = summary;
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
