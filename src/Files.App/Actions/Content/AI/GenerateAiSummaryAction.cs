// Copyright (c) Files Community
// Licensed under the MIT License.

using Windows.Storage;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class GenerateAiSummaryAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;
		private readonly IAiTranslationService translationService;
		private readonly IAiSettingsService settingsService;
		private readonly IAiServiceResolver serviceResolver;

		public string Label
			=> Strings.GenerateAiSummary.GetLocalizedResource();

		public string Description
			=> Strings.GenerateAiSummaryDescription.GetLocalizedResource();

		public bool IsExecutable
			=> serviceResolver.IsAvailable(AiServiceSlot.Summary)
				&& translationService.CanSummarize
				&& context.PageType is ContentPageTypes.Folder or ContentPageTypes.Library
				// The results are only visible in the details view and in the mind map structures that draw AI lines
				&& (context.PageLayoutType == typeof(DetailsLayoutPage)
					|| context.ShellPage?.SlimContentPage is MindMapLayoutPage { ShowsAiLines: true })
				&& context.SelectedItems.Count > 0
				&& context.SelectedItems.All(i => i.PrimaryItemAttribute == StorageItemTypes.File)
				// One request chain at a time, so a running session would drop this request, unless the
				// session of the mind map takes the files into its queue.
				&& (context.ShellPage is not { } page || AcceptsSummary(page));

		public GenerateAiSummaryAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			translationService = Ioc.Default.GetRequiredService<IAiTranslationService>();
			settingsService = Ioc.Default.GetRequiredService<IAiSettingsService>();
			serviceResolver = Ioc.Default.GetRequiredService<IAiServiceResolver>();

			context.PropertyChanged += Context_PropertyChanged;
			settingsService.PropertyChanged += SettingsService_PropertyChanged;
			translationService.SessionChanged += TranslationService_SessionChanged;
			Ioc.Default.GetRequiredService<IUserSettingsService>().LayoutSettingsService.PropertyChanged += LayoutSettingsService_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			// The summary service can become unavailable between the check and the call.
			if (!IsExecutable || !translationService.CanSummarize || context.ShellPage is not { } page)
				return Task.CompletedTask;

			// The summary is written into a column that is hidden until a run shows it.
			if (context.ShellPage?.SlimContentPage is DetailsLayoutPage detailsPage)
				detailsPage.SetAiColumnsVisible(true);

			return translationService.GenerateFileSummariesAsync(page, context.SelectedItems);
		}

		// Whether the page takes a summary now: no session runs, or the mind map draws AI lines and its
		// session queues the files while it translates. A session that only summarizes drops the request.
		private bool AcceptsSummary(IShellPage page)
			=> !translationService.IsRunning(page)
				|| (page.SlimContentPage is MindMapLayoutPage { ShowsAiLines: true }
					&& translationService.QueuesSummaries(page));

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.PageType)
				or nameof(IContentPageContext.PageLayoutType)
				or nameof(IContentPageContext.SelectedItems))
				OnPropertyChanged(nameof(IsExecutable));
		}

		private void SettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			OnPropertyChanged(nameof(IsExecutable));
		}

		// The structure of the mind map decides whether the map draws AI lines and shows summaries
		private void LayoutSettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ILayoutSettingsService.MindMapStructure))
				OnPropertyChanged(nameof(IsExecutable));
		}

		private void TranslationService_SessionChanged(object? sender, IShellPage page)
		{
			OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
