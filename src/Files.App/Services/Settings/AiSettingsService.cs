// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Services.Settings
{
	internal sealed partial class AiSettingsService : BaseObservableJsonSettings, IAiSettingsService
	{
		public AiSettingsService(ISettingsSharingContext settingsSharingContext)
		{
			// Register root
			RegisterSettingsContext(settingsSharingContext);
		}

		/// <inheritdoc/>
		public string TranslationPresetId
		{
			get => Get("tencent-hy-mt") ?? "tencent-hy-mt";
			set => Set(value);
		}

		/// <inheritdoc/>
		public bool TranslationUsesBuiltInService
		{
			get => Get(true);
			set => Set(value);
		}

		/// <inheritdoc/>
		public bool TranslationUsesSummaryService
		{
			get => Get(false);
			set => Set(value);
		}

		/// <inheritdoc/>
		public string TranslationEndpointUrl
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string TranslationModelName
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string SummaryPresetId
		{
			get => Get("tencent-hy4-flash") ?? "tencent-hy4-flash";
			set => Set(value);
		}

		/// <inheritdoc/>
		public bool SummaryUsesBuiltInService
		{
			get => Get(true);
			set => Set(value);
		}

		/// <inheritdoc/>
		public bool SummaryUsesTranslationService
		{
			get => Get(false);
			set => Set(value);
		}

		/// <inheritdoc/>
		public string SummaryEndpointUrl
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string SummaryModelName
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string TargetLanguage
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string ResolveTargetLanguage()
		{
			if (!string.IsNullOrWhiteSpace(TargetLanguage))
				return TargetLanguage;

			return AppLanguageHelper.PreferredLanguage.Code ?? "en-US";
		}

		protected override void RaiseOnSettingChangedEvent(object sender, SettingChangedEventArgs e)
		{
			base.RaiseOnSettingChangedEvent(sender, e);
		}
	}
}
