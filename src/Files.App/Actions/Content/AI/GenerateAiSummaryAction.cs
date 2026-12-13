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
				// The results are only visible in the details view, so no other layout may start a run.
				&& context.PageLayoutType == typeof(DetailsLayoutPage)
				&& context.SelectedItems.Count > 0
				&& context.SelectedItems.All(i => i.PrimaryItemAttribute == StorageItemTypes.File)
				// One request chain at a time, so a running session would drop this request.
				&& (context.ShellPage is not { } page || !translationService.IsRunning(page));

		public GenerateAiSummaryAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			translationService = Ioc.Default.GetRequiredService<IAiTranslationService>();
			settingsService = Ioc.Default.GetRequiredService<IAiSettingsService>();
			serviceResolver = Ioc.Default.GetRequiredService<IAiServiceResolver>();

			context.PropertyChanged += Context_PropertyChanged;
			settingsService.PropertyChanged += SettingsService_PropertyChanged;
			translationService.SessionChanged += TranslationService_SessionChanged;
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

		private void TranslationService_SessionChanged(object? sender, IShellPage page)
		{
			OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
