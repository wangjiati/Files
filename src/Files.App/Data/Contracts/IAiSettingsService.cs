// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAiSettingsService : IBaseSettingsService, INotifyPropertyChanged
	{
		/// <summary>
		/// Gets or sets the API type of the AI provider.
		/// </summary>
		AiApiType ApiType { get; set; }

		/// <summary>
		/// Gets or sets the base URL of the AI endpoint.
		/// </summary>
		string EndpointUrl { get; set; }

		/// <summary>
		/// Gets or sets the name of the AI model.
		/// </summary>
		string ModelName { get; set; }

		/// <summary>
		/// Gets or sets the language code the AI replies in. An empty value follows the interface language.
		/// </summary>
		string TargetLanguage { get; set; }

		/// <summary>
		/// Gets a value that indicates whether the endpoint URL and the model name are set.
		/// </summary>
		bool IsConfigured { get; }

		/// <summary>
		/// Resolves the language code the AI replies in, falling back to the interface language.
		/// </summary>
		string ResolveTargetLanguage();
	}
}
