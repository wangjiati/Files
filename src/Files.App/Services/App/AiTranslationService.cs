// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;

namespace Files.App.Services
{
	/// <summary>
	/// Keeps one AI translation session per shell page.
	/// </summary>
	internal sealed class AiTranslationService : IAiTranslationService
	{
		private readonly IAiClient _client;
		private readonly IAiTranslationCache _cache;
		private readonly IAiSettingsService _settings;

		// Pages are compared by instance so that two pages of the same folder keep their own session.
		private readonly Dictionary<object, AiTranslationSession> _sessions = new(ReferenceEqualityComparer.Instance);

		public AiTranslationService(IAiClient client, IAiTranslationCache cache, IAiSettingsService settings)
		{
			_client = client;
			_cache = cache;
			_settings = settings;
		}

		/// <inheritdoc/>
		public event EventHandler<IShellPage>? SessionChanged;

		/// <inheritdoc/>
		public bool IsRunning(IShellPage page)
			=> _sessions.TryGetValue(page, out var session) && session.IsRunning;

		/// <inheritdoc/>
		public (int Done, int Total) GetProgress(IShellPage page)
			=> _sessions.TryGetValue(page, out var session) ? (session.Done, session.Total) : (0, 0);

		/// <inheritdoc/>
		public async Task StartAsync(IShellPage page)
		{
			Stop(page);

			var session = CreateSession(page);
			session.ProgressChanged += (_, _) => SessionChanged?.Invoke(this, page);
			_sessions[page] = session;

			// The session marks itself running and fills the cached values before its first request.
			var run = session.StartAsync();
			SessionChanged?.Invoke(this, page);

			try
			{
				await run;
			}
			finally
			{
				SessionChanged?.Invoke(this, page);
			}
		}

		/// <inheritdoc/>
		public void Stop(IShellPage page)
		{
			if (!_sessions.TryGetValue(page, out var session))
				return;

			session.Stop();
			SessionChanged?.Invoke(this, page);
		}

		/// <inheritdoc/>
		public async Task GenerateFileSummariesAsync(IShellPage page, IReadOnlyList<ListedItem> files)
		{
			if (!_sessions.TryGetValue(page, out var session))
			{
				session = CreateSession(page);
				_sessions[page] = session;
			}

			SessionChanged?.Invoke(this, page);

			try
			{
				await session.SummarizeFilesAsync(files);
			}
			finally
			{
				SessionChanged?.Invoke(this, page);
			}
		}

		private AiTranslationSession CreateSession(IShellPage page)
		{
			string folderPath = page.ShellViewModel?.CurrentFolder?.ItemPath ?? string.Empty;

			return new AiTranslationSession(
				page.ShellViewModel?.GetFullItemListSnapshot() ?? [],
				_client,
				_cache,
				_settings.ResolveTargetLanguage(),
				() => page.ShellViewModel?.CurrentFolder?.ItemPath == folderPath);
		}
	}
}
