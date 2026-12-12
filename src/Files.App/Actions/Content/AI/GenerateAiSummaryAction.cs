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

		public string Label
			=> Strings.GenerateAiSummary.GetLocalizedResource();

		public string Description
			=> Strings.GenerateAiSummaryDescription.GetLocalizedResource();

		public bool IsExecutable
			=> settingsService.IsConfigured
				&& context.PageType is ContentPageTypes.Folder or ContentPageTypes.Library
				&& context.SelectedItems.Count > 0
				&& context.SelectedItems.All(i => i.PrimaryItemAttribute == StorageItemTypes.File);

		public GenerateAiSummaryAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			translationService = Ioc.Default.GetRequiredService<IAiTranslationService>();
			settingsService = Ioc.Default.GetRequiredService<IAiSettingsService>();

			context.PropertyChanged += Context_PropertyChanged;
			settingsService.PropertyChanged += SettingsService_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (!IsExecutable || context.ShellPage is not { } page)
				return Task.CompletedTask;

			return translationService.GenerateFileSummariesAsync(page, context.SelectedItems);
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.PageType) or nameof(IContentPageContext.SelectedItems))
				OnPropertyChanged(nameof(IsExecutable));
		}

		private void SettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
