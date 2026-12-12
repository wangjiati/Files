// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using System.Runtime.CompilerServices;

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

		// A page that is no longer used must not keep its session and item snapshot alive.
		private readonly ConditionalWeakTable<IShellPage, AiTranslationSession> _sessions = new();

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
		public Task StartAsync(IShellPage page)
		{
			Stop(page);

			var weakPage = new WeakReference<IShellPage>(page);
			var session = CreateSession(page, weakPage);
			session.ProgressChanged += (_, _) => RaiseSessionChanged(weakPage);
			_sessions.AddOrUpdate(page, session);

			// The session marks itself running and fills the cached values before its first request.
			var run = session.StartAsync();
			RaiseSessionChanged(weakPage);

			return FinishAsync(run, weakPage);
		}

		/// <inheritdoc/>
		public void Stop(IShellPage page)
		{
			if (!_sessions.TryGetValue(page, out var session))
				return;

			session.Stop();
			RaiseSessionChanged(new WeakReference<IShellPage>(page));
		}

		/// <inheritdoc/>
		public Task GenerateFileSummariesAsync(IShellPage page, IReadOnlyList<ListedItem> files)
		{
			var weakPage = new WeakReference<IShellPage>(page);

			if (!_sessions.TryGetValue(page, out var session))
			{
				session = CreateSession(page, weakPage);
				_sessions.AddOrUpdate(page, session);
			}

			var run = session.SummarizeFilesAsync(files);
			RaiseSessionChanged(weakPage);

			return FinishAsync(run, weakPage);
		}

		private async Task FinishAsync(Task run, WeakReference<IShellPage> weakPage)
		{
			try
			{
				await run;
			}
			finally
			{
				RaiseSessionChanged(weakPage);
			}
		}

		private AiTranslationSession CreateSession(IShellPage page, WeakReference<IShellPage> weakPage)
		{
			string folderPath = page.ShellViewModel?.CurrentFolder?.ItemPath ?? string.Empty;

			return new AiTranslationSession(
				page.ShellViewModel?.GetFullItemListSnapshot() ?? [],
				_client,
				_cache,
				_settings.ResolveTargetLanguage(),
				// A page that cannot be reached anymore is no longer the target of the session.
				() => weakPage.TryGetTarget(out var target) && target.ShellViewModel?.CurrentFolder?.ItemPath == folderPath);
		}

		private void RaiseSessionChanged(WeakReference<IShellPage> weakPage)
		{
			if (!weakPage.TryGetTarget(out var page))
				return;

			// Handlers update bound properties, so the event is raised on the UI thread.
			if (App.UiDispatcher is not { } dispatcher)
			{
				SessionChanged?.Invoke(this, page);
				return;
			}

			dispatcher.TryEnqueue(() => SessionChanged?.Invoke(this, page));
		}
	}
}
