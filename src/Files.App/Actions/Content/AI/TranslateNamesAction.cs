// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class TranslateNamesAction : ObservableObject, IToggleAction
	{
		private readonly IContentPageContext context;
		private readonly IAiTranslationService translationService;
		private readonly IAiSettingsService settingsService;
		private readonly IAiServiceResolver serviceResolver;

		public string Label
			=> IsOn
				? Strings.StopTranslating.GetLocalizedResource()
				: Strings.StartTranslating.GetLocalizedResource();

		public string ExtendedLabel
		{
			get
			{
				if (context.ShellPage is not { } page || !translationService.IsRunning(page))
					return Label;

				var (done, total) = translationService.GetProgress(page);

				return Strings.AiTranslateProgress.GetLocalizedFormatResource(done, total);
			}
		}

		public string Description
			=> IsOn
				? Strings.StopTranslatingDescription.GetLocalizedResource()
				: Strings.StartTranslatingDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Settings.General.Translate");

		public bool IsOn
			=> context.ShellPage is { } page && translationService.IsRunning(page);

		public bool IsExecutable
			=> IsOn || (serviceResolver.IsAvailable(AiServiceSlot.Translation)
				&& context.PageType is ContentPageTypes.Folder or ContentPageTypes.Library
				// The results are only visible in the details view and in the mind map structures that draw AI lines
				&& (context.PageLayoutType == typeof(DetailsLayoutPage)
					|| context.ShellPage?.SlimContentPage is MindMapLayoutPage { ShowsAiLines: true }));

		public TranslateNamesAction()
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

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (!IsExecutable || context.ShellPage is not { } page)
				return;

			if (IsOn)
			{
				translationService.Stop(page);
				return;
			}

			if (context.ShellPage?.SlimContentPage is DetailsLayoutPage detailsPage)
				detailsPage.SetAiColumnsVisible(true);

			await translationService.StartAsync(page);
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageType) or nameof(IContentPageContext.PageLayoutType))
				RefreshState();
		}

		private void SettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			RefreshState();
		}

		// The structure of the mind map decides whether the map draws AI lines and may start a run
		private void LayoutSettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ILayoutSettingsService.MindMapStructure))
				RefreshState();
		}

		private void TranslationService_SessionChanged(object? sender, IShellPage page)
		{
			RefreshState();
		}

		private void RefreshState()
		{
			OnPropertyChanged(nameof(IsOn));
			OnPropertyChanged(nameof(Label));
			OnPropertyChanged(nameof(ExtendedLabel));
			OnPropertyChanged(nameof(Description));
			OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
