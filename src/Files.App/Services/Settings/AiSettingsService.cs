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
		public AiApiType ApiType
		{
			get => Get(AiApiType.OpenAiCompatible);
			set => Set(value);
		}

		/// <inheritdoc/>
		public string EndpointUrl
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		/// <inheritdoc/>
		public string ModelName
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
		public bool IsConfigured => !string.IsNullOrWhiteSpace(EndpointUrl) && !string.IsNullOrWhiteSpace(ModelName);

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
