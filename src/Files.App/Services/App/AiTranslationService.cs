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
		private readonly Func<AiServiceSlot, IAiClient> _clientFactory;
		private readonly IAiTranslationCache _cache;
		private readonly IAiSettingsService _settings;
		private readonly IAiServiceResolver _resolver;

		// A page that is no longer used must not keep its session and item snapshot alive.
		private readonly ConditionalWeakTable<IShellPage, PageSession> _sessions = new();

		public AiTranslationService(IAiTranslationCache cache, IAiSettingsService settings, IAiServiceResolver resolver, Func<AiServiceSlot, IAiClient> clientFactory)
		{
			_cache = cache;
			_settings = settings;
			_resolver = resolver;
			_clientFactory = clientFactory;
		}

		/// <inheritdoc/>
		public event EventHandler<IShellPage>? SessionChanged;

		/// <inheritdoc/>
		public bool CanSummarize
			=> _resolver.IsAvailable(AiServiceSlot.Summary) && _resolver.GetPreset(AiServiceSlot.Summary).SupportsSummary;

		/// <inheritdoc/>
		public bool IsRunning(IShellPage page)
			=> _sessions.TryGetValue(page, out var pageSession) && pageSession.Session.IsRunning;

		/// <inheritdoc/>
		public bool IsTranslating(IShellPage page)
			=> _sessions.TryGetValue(page, out var pageSession) && pageSession.Session.IsTranslating;

		/// <inheritdoc/>
		public bool QueuesSummaries(IShellPage page)
			=> _sessions.TryGetValue(page, out var pageSession) && pageSession.Session.QueuesSummaries;

		/// <inheritdoc/>
		public (int Done, int Total) GetProgress(IShellPage page)
			=> _sessions.TryGetValue(page, out var pageSession) ? (pageSession.Session.Done, pageSession.Session.Total) : (0, 0);

		/// <inheritdoc/>
		public Task StartAsync(IShellPage page)
		{
			Stop(page);

			// The session that is replaced must not react to the page anymore.
			if (_sessions.TryGetValue(page, out var previous))
				previous.Detach();

			var weakPage = new WeakReference<IShellPage>(page);
			var pageSession = CreateSession(page, weakPage);
			pageSession.Session.ProgressChanged += (_, _) => RaiseSessionChanged(weakPage);
			_sessions.AddOrUpdate(page, pageSession);
			pageSession.RunStarted();

			// The session marks itself running and fills the cached values before its first request.
			var run = pageSession.Session.StartAsync();
			RaiseSessionChanged(weakPage);

			return FinishAsync(pageSession, run, weakPage);
		}

		/// <inheritdoc/>
		public void Stop(IShellPage page)
		{
			if (!_sessions.TryGetValue(page, out var pageSession))
				return;

			pageSession.Session.Stop();
			RaiseSessionChanged(new WeakReference<IShellPage>(page));
		}

		/// <inheritdoc/>
		public Task GenerateFileSummariesAsync(IShellPage page, IReadOnlyList<ListedItem> files)
		{
			// The summary service can become unavailable between the check of the action and this call.
			if (!CanSummarize)
				return Task.CompletedTask;

			var weakPage = new WeakReference<IShellPage>(page);

			// A run that is still in progress keeps its session; one that ended still points at the folder it started in.
			if (!_sessions.TryGetValue(page, out var pageSession) || !pageSession.Session.IsRunning)
			{
				if (pageSession is not null)
				{
					pageSession.Session.Stop();
					pageSession.Detach();
					_sessions.Remove(page);
				}

				pageSession = CreateSession(page, weakPage);
				_sessions.AddOrUpdate(page, pageSession);
			}

			pageSession.RunStarted();

			var run = pageSession.Session.SummarizeFilesAsync(files);
			RaiseSessionChanged(weakPage);

			return FinishAsync(pageSession, run, weakPage);
		}

		private async Task FinishAsync(PageSession pageSession, Task run, WeakReference<IShellPage> weakPage)
		{
			try
			{
				await run;
			}
			finally
			{
				pageSession.RunFinished();
				RaiseSessionChanged(weakPage);
			}
		}

		private PageSession CreateSession(IShellPage page, WeakReference<IShellPage> weakPage)
		{
			string folderPath = page.ShellViewModel?.CurrentFolder?.ItemPath ?? string.Empty;
			var source = page.SlimContentPage as IAiItemSource;

			// The source is part of the page, so the session must not keep the page alive through it.
			WeakReference<IAiItemSource>? weakSource = source is null ? null : new(source);

			var session = new AiTranslationSession(
				source?.GetItems() ?? page.ShellViewModel?.GetFullItemListSnapshot() ?? [],
				_clientFactory(AiServiceSlot.Translation),
				CanSummarize ? _clientFactory(AiServiceSlot.Summary) : null,
				_cache,
				_settings.ResolveTargetLanguage(),
				// A page that cannot be reached anymore is no longer the target of the session.
				() => weakPage.TryGetTarget(out var target)
					&& target.ShellViewModel?.CurrentFolder?.ItemPath == folderPath
					&& (weakSource is null || (weakSource.TryGetTarget(out var current) && ReferenceEquals(target.SlimContentPage, current))),
				source);

			return new PageSession(this, page, weakPage, session);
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

		// A page must not report a session whose list is gone, so that its next run starts from a new one.
		private void RemoveSession(WeakReference<IShellPage> weakPage, PageSession pageSession)
		{
			if (!weakPage.TryGetTarget(out var page))
				return;

			if (_sessions.TryGetValue(page, out var current) && ReferenceEquals(current, pageSession))
				_sessions.Remove(page);
		}

		/// <summary>
		/// Holds the session of one page and stops it as soon as the page leaves the list it writes into.
		/// </summary>
		private sealed class PageSession
		{
			private readonly AiTranslationService _service;
			private readonly WeakReference<IShellPage> _weakPage;
			private readonly WeakReference<ShellViewModel>? _weakViewModel;
			private readonly WeakReference<IAiItemSource>? _weakSource;
			private readonly string _workingDirectory;
			private readonly ShellViewModel.WorkingDirectoryModifiedEventHandler _workingDirectoryModified;
			private readonly ShellViewModel.ItemLoadStatusChangedEventHandler _itemLoadStatusChanged;
			private readonly EventHandler _itemsChanged;
			private readonly object _lock = new();

			private int _runs;
			private bool _attached;

			public AiTranslationSession Session { get; }

			public PageSession(AiTranslationService service, IShellPage page, WeakReference<IShellPage> weakPage, AiTranslationSession session)
			{
				_service = service;
				_weakPage = weakPage;
				Session = session;

				var viewModel = page.ShellViewModel;

				// The path the session started in; only a different one leaves the session's items behind.
				_workingDirectory = viewModel?.WorkingDirectory ?? string.Empty;
				_weakViewModel = viewModel is null ? null : new WeakReference<ShellViewModel>(viewModel);
				_weakSource = page.SlimContentPage is IAiItemSource source ? new WeakReference<IAiItemSource>(source) : null;

				// The handlers are kept, so that the subscription can be removed again.
				_workingDirectoryModified = OnWorkingDirectoryModified;
				_itemLoadStatusChanged = OnItemLoadStatusChanged;
				_itemsChanged = OnItemsChanged;
			}

			/// <summary>
			/// Subscribes to the page for the duration of a run.
			/// </summary>
			public void RunStarted()
			{
				lock (_lock)
				{
					_runs++;
					AttachCore();
				}
			}

			/// <summary>
			/// Unsubscribes once the last run of the session ended.
			/// </summary>
			public void RunFinished()
			{
				lock (_lock)
				{
					if (--_runs <= 0)
						DetachCore();
				}
			}

			public void Detach()
			{
				lock (_lock)
				{
					DetachCore();
				}
			}

			private void AttachCore()
			{
				if (_attached || _weakViewModel is null || !_weakViewModel.TryGetTarget(out var viewModel))
					return;

				viewModel.WorkingDirectoryModified += _workingDirectoryModified;
				viewModel.ItemLoadStatusChanged += _itemLoadStatusChanged;

				if (_weakSource is not null && _weakSource.TryGetTarget(out var source))
					source.ItemsChanged += _itemsChanged;

				_attached = true;
			}

			private void DetachCore()
			{
				if (!_attached)
					return;

				_attached = false;

				if (_weakSource is not null && _weakSource.TryGetTarget(out var source))
					source.ItemsChanged -= _itemsChanged;

				if (_weakViewModel is null || !_weakViewModel.TryGetTarget(out var viewModel))
					return;

				viewModel.WorkingDirectoryModified -= _workingDirectoryModified;
				viewModel.ItemLoadStatusChanged -= _itemLoadStatusChanged;
			}

			private void OnItemsChanged(object? sender, EventArgs e)
				=> Session.SourceChanged();

			private void OnWorkingDirectoryModified(object? sender, WorkingDirectoryModifiedEventArgs e)
			{
				// A layout switch keeps the same list, while pages that load no list, such as Home, leave the folder behind.
				if (string.Equals(e.Path, _workingDirectory, StringComparison.OrdinalIgnoreCase))
					return;

				StopForInvalidatedList();
			}

			private void OnItemLoadStatusChanged(object? sender, ItemLoadStatusChangedEventArgs e)
			{
				// A reload, whether by navigation, refresh or the directory watcher, replaces the items the session writes into.
				if (e.Status is not ItemLoadStatusChangedEventArgs.ItemLoadStatus.Starting)
					return;

				StopForInvalidatedList();
			}

			private void StopForInvalidatedList()
			{
				Session.Stop();
				_service.RemoveSession(_weakPage, this);
				_service.RaiseSessionChanged(_weakPage);
			}
		}
	}
}
