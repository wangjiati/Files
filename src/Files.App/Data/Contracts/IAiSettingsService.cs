// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAiSettingsService : IBaseSettingsService, INotifyPropertyChanged
	{
		/// <summary>
		/// Gets or sets the identifier of the preset of the name translation service.
		/// </summary>
		string TranslationPresetId { get; set; }

		/// <summary>
		/// Gets or sets a value that indicates whether the name translation uses the built-in service of its preset.
		/// </summary>
		bool TranslationUsesBuiltInService { get; set; }

		/// <summary>
		/// Gets or sets a value that indicates whether the name translation uses the summary service.
		/// </summary>
		bool TranslationUsesSummaryService { get; set; }

		/// <summary>
		/// Gets or sets the base URL of the name translation endpoint. An empty value uses the default of the preset.
		/// </summary>
		string TranslationEndpointUrl { get; set; }

		/// <summary>
		/// Gets or sets the name of the name translation model. An empty value uses the default of the preset.
		/// </summary>
		string TranslationModelName { get; set; }

		/// <summary>
		/// Gets or sets the identifier of the preset of the summary service.
		/// </summary>
		string SummaryPresetId { get; set; }

		/// <summary>
		/// Gets or sets a value that indicates whether the summary uses the built-in service of its preset.
		/// </summary>
		bool SummaryUsesBuiltInService { get; set; }

		/// <summary>
		/// Gets or sets a value that indicates whether the summary service uses the name translation service.
		/// </summary>
		bool SummaryUsesTranslationService { get; set; }

		/// <summary>
		/// Gets or sets the base URL of the summary endpoint. An empty value uses the default of the preset.
		/// </summary>
		string SummaryEndpointUrl { get; set; }

		/// <summary>
		/// Gets or sets the name of the summary model. An empty value uses the default of the preset.
		/// </summary>
		string SummaryModelName { get; set; }

		/// <summary>
		/// Gets or sets the language code the AI replies in. An empty value follows the interface language.
		/// </summary>
		string TargetLanguage { get; set; }

		/// <summary>
		/// Resolves the language code the AI replies in, falling back to the interface language.
		/// </summary>
		string ResolveTargetLanguage();
	}
}
