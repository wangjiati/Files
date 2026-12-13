// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Translates the names and summarizes the folders of one item list, one request at a time.
	/// </summary>
	internal sealed class AiTranslationSession
	{
		private const int BatchSize = 20;
		private const int MaxChildren = 50;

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
		/// Occurs after every finished batch.
		/// </summary>
		public event EventHandler? ProgressChanged;

		/// <summary>
		/// Translates and summarizes the items that have no value yet, one batch at a time.
		/// </summary>
		/// <param name="cancellationToken">The token to cancel the run.</param>
		public async Task StartAsync(CancellationToken cancellationToken = default)
		{
			if (Volatile.Read(ref _summaryCts) is not null)
				return;

			using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

			// The run that owns the request source keeps it, so a second run returns without starting.
			if (Interlocked.CompareExchange(ref _translationCts, cts, null) is not null)
				return;

			Total = _items.Count;

			try
			{
				FillFromCache();
				Done = CountTranslated();

				// The batches read folders, send requests and write back item properties, so they must not run on the caller's thread.
				await Task.Run(() => RunBatchesAsync(cts.Token)).ConfigureAwait(false);
			}
			finally
			{
				Interlocked.CompareExchange(ref _translationCts, null, cts);
				await _cache.SaveAsync();
			}
		}

		/// <summary>
		/// Cancels the request that is in flight, keeping the results that already arrived.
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

		private async Task RunBatchesAsync(CancellationToken cancellationToken)
		{
			foreach (var batch in _items.Where(NeedsRequest).Chunk(GetBatchSize(_translationClient)))
			{
				if (cancellationToken.IsCancellationRequested)
					break;

				if (!_isCurrent())
				{
					Stop();
					break;
				}

				if (!await TranslateBatchAsync(batch, cancellationToken))
					break;

				Done = CountTranslated();
				ProgressChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		private async Task SummarizeAsync(IReadOnlyList<ListedItem> files, CancellationToken cancellationToken)
		{
			foreach (var file in files)
			{
				if (cancellationToken.IsCancellationRequested)
					break;

				if (!_isCurrent())
				{
					Stop();
					break;
				}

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

		private async Task<bool> TranslateBatchAsync(IReadOnlyList<ListedItem> batch, CancellationToken cancellationToken)
		{
			var names = batch.Select(item => item.ItemNameRaw ?? string.Empty).ToArray();

			try
			{
				var translations = await _translationClient.TranslateNamesAsync(names, _language, cancellationToken);

				// The list can be replaced while the request is in flight, so a cancelled reply must not be written back.
				if (cancellationToken.IsCancellationRequested)
					return false;

				if (translations.Count != batch.Count)
				{
					// A reply that does not cover the batch must not write back any item of it.
					App.Logger?.LogWarning("The AI reply contained {ReplyCount} translations for {BatchCount} requested items.", translations.Count, batch.Count);
					MarkBatchFailed(batch, Strings.AiReplyMismatch.GetLocalizedResource());
					return true;
				}

				ApplyTranslations(batch, translations);
			}
			catch (Exception) when (cancellationToken.IsCancellationRequested)
			{
				// The session was stopped; the results that already arrived stay.
				return false;
			}
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The AI translation request for {Count} items failed.", batch.Count);
				MarkBatchFailed(batch, GetErrorMessage(ex));
				return true;
			}

			return _summaryClient is null || await SummarizeBatchAsync(batch, cancellationToken);
		}

		private async Task<bool> SummarizeBatchAsync(IReadOnlyList<ListedItem> batch, CancellationToken cancellationToken)
		{
			var folders = batch.Where(item => item.IsFolder).ToArray();

			// The summary service has a limit of its own, which can be lower than the one the translation batch was built with.
			foreach (var chunk in folders.Chunk(GetBatchSize(_summaryClient!)))
			{
				if (cancellationToken.IsCancellationRequested)
					return false;

				if (!await SummarizeFoldersAsync(chunk, cancellationToken))
					return false;
			}

			return true;
		}

		private async Task<bool> SummarizeFoldersAsync(IReadOnlyList<ListedItem> folders, CancellationToken cancellationToken)
		{
			var descriptors = folders
				.Select(folder => new AiFolderDescriptor(folder.ItemNameRaw ?? string.Empty, GetChildNames(folder.ItemPath)))
				.ToArray();

			try
			{
				var summaries = await _summaryClient!.SummarizeFoldersAsync(descriptors, _language, cancellationToken);

				// The list can be replaced while the request is in flight, so a cancelled reply must not be written back.
				if (cancellationToken.IsCancellationRequested)
					return false;

				if (summaries.Count != folders.Count)
				{
					App.Logger?.LogWarning("The AI reply contained {ReplyCount} summaries for {FolderCount} requested folders.", summaries.Count, folders.Count);
					MarkSummariesFailed(folders, Strings.AiReplyMismatch.GetLocalizedResource());
					return true;
				}

				ApplySummaries(folders, summaries);
			}
			catch (Exception) when (cancellationToken.IsCancellationRequested)
			{
				return false;
			}
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The AI summary request for {Count} folders failed.", folders.Count);
				MarkSummariesFailed(folders, GetErrorMessage(ex));
			}

			return true;
		}

		private void ApplyTranslations(IReadOnlyList<ListedItem> batch, IReadOnlyList<string?> translations)
		{
			for (int index = 0; index < batch.Count; index++)
			{
				var item = batch[index];
				string? translation = translations[index];

				// A name the reply leaves out stays untranslated and reports why.
				if (string.IsNullOrEmpty(translation))
				{
					item.TranslatedNameError = Strings.AiReplyMissingItem.GetLocalizedResource();
					continue;
				}

				item.TranslatedName = translation;
				item.TranslatedNameError = null;
				CacheTranslation(item, translation);
			}
		}

		private void ApplySummaries(IReadOnlyList<ListedItem> folders, IReadOnlyList<string?> summaries)
		{
			for (int index = 0; index < folders.Count; index++)
			{
				var folder = folders[index];
				string? summary = summaries[index];

				// An earlier failed request must not keep its summary error on a folder that this batch answered.
				folder.AiSummaryError = null;

				// A folder summary that the reply leaves out stays blank instead of showing an error.
				if (string.IsNullOrEmpty(summary))
					continue;

				folder.AiSummary = summary;
				CacheSummary(folder, summary);
			}
		}

		private static void MarkBatchFailed(IReadOnlyList<ListedItem> batch, string message)
		{
			foreach (var item in batch)
			{
				item.TranslatedNameError = message;

				// Only folders have a summary request in this path, so a failed batch must not mark the summary column of files.
				if (item.IsFolder)
					item.AiSummaryError = message;
			}
		}

		private static void MarkSummariesFailed(IReadOnlyList<ListedItem> folders, string message)
		{
			foreach (var folder in folders)
				folder.AiSummaryError = message;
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

		private bool NeedsRequest(ListedItem item)
			=> string.IsNullOrEmpty(item.TranslatedName) || (CanSummarize && item.IsFolder && string.IsNullOrEmpty(item.AiSummary));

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
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException or ArgumentException)
			{
				return [];
			}
		}
	}
}
