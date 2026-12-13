// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Defines constants that specify how a reply is prompted and parsed.
	/// </summary>
	internal enum AiPromptStyle
	{
		/// <summary>
		/// One reply line per item, separated by a delimiter.
		/// </summary>
		Delimited,

		/// <summary>
		/// One JSON object per item.
		/// </summary>
		JsonObjects,
	}

	/// <summary>
	/// Defines constants that specify how the name of the reply language is written in a prompt.
	/// </summary>
	internal enum AiLanguageStyle
	{
		/// <summary>
		/// The name of the language in Chinese.
		/// </summary>
		ChineseName,

		/// <summary>
		/// The English name of the language.
		/// </summary>
		EnglishName,
	}

	/// <summary>
	/// Holds the extra fields a preset adds to a request.
	/// </summary>
	/// <param name="DisableThinking">A value that indicates whether the service is asked not to think before it replies.</param>
	/// <param name="ReasoningEffort">The effort the service spends on reasoning, or null to leave it to the service.</param>
	internal sealed record AiRequestTuning(bool DisableThinking = false, string? ReasoningEffort = null);

	/// <summary>
	/// Holds everything that drives one kind of AI service.
	/// </summary>
	/// <remarks>
	/// A slot in built-in mode sends its requests with the built-in endpoint, model and key of its preset, and ignores the key and the values the user saved.
	/// A slot in custom mode sends only what the user entered, so it never falls back to the built-in values.
	/// </remarks>
	/// <param name="Id">The identifier that is stored in the settings of a service slot.</param>
	/// <param name="ApiType">The API the service speaks.</param>
	/// <param name="PromptStyle">The way the reply is prompted and parsed.</param>
	/// <param name="LanguageStyle">The way the name of the reply language is written in a prompt.</param>
	/// <param name="SupportsSummary">A value that indicates whether the service can summarize folders and files.</param>
	/// <param name="SupportsStreaming">A value that indicates whether the service can reply as a stream.</param>
	/// <param name="MaxBatchSize">The number of items one request may carry.</param>
	/// <param name="MaxFolderChildren">The number of child names one folder item may carry, or zero for none.</param>
	/// <param name="DefaultEndpointUrl">The endpoint URL of the built-in service, or null when the preset has none.</param>
	/// <param name="DefaultModel">The model of the built-in service, or null when the preset has none.</param>
	/// <param name="BuiltInApiKey">The key of the built-in service, or null when the preset has none.</param>
	/// <param name="BuiltInExpiresOn">The day after which the built-in key is no longer used.</param>
	/// <param name="Tuning">The extra fields the requests of the service carry.</param>
	internal sealed record AiServicePreset(
		string Id,
		AiApiType ApiType,
		AiPromptStyle PromptStyle,
		AiLanguageStyle LanguageStyle,
		bool SupportsSummary,
		bool SupportsStreaming,
		int MaxBatchSize,
		int MaxFolderChildren,
		string? DefaultEndpointUrl,
		string? DefaultModel,
		string? BuiltInApiKey,
		DateOnly? BuiltInExpiresOn,
		AiRequestTuning Tuning);

	/// <summary>
	/// Holds the presets an AI service slot can be set to.
	/// </summary>
	internal static class AiServicePresets
	{
		private static readonly Dictionary<string, AiServicePreset> PresetsById = new(StringComparer.Ordinal)
		{
			["tencent-hy-mt"] = new(
				Id: "tencent-hy-mt",
				ApiType: AiApiType.OpenAiCompatible,
				PromptStyle: AiPromptStyle.Delimited,
				LanguageStyle: AiLanguageStyle.ChineseName,
				SupportsSummary: false,
				SupportsStreaming: true,
				MaxBatchSize: 20,
				MaxFolderChildren: 0,
				DefaultEndpointUrl: AiBuiltInServices.EndpointUrl,
				DefaultModel: AiBuiltInServices.TranslationModel,
				BuiltInApiKey: AiBuiltInServices.TranslationApiKey,
				BuiltInExpiresOn: AiBuiltInServices.ExpiresOn,
				Tuning: new AiRequestTuning()),

			["tencent-hy4-flash"] = new(
				Id: "tencent-hy4-flash",
				ApiType: AiApiType.OpenAiCompatible,
				PromptStyle: AiPromptStyle.JsonObjects,
				LanguageStyle: AiLanguageStyle.EnglishName,
				SupportsSummary: true,
				SupportsStreaming: true,
				MaxBatchSize: 20,
				MaxFolderChildren: 50,
				DefaultEndpointUrl: AiBuiltInServices.EndpointUrl,
				DefaultModel: AiBuiltInServices.SummaryModel,
				BuiltInApiKey: AiBuiltInServices.SummaryApiKey,
				BuiltInExpiresOn: AiBuiltInServices.ExpiresOn,
				Tuning: new AiRequestTuning(DisableThinking: true)),

			["openai-chat"] = new(
				Id: "openai-chat",
				ApiType: AiApiType.OpenAiCompatible,
				PromptStyle: AiPromptStyle.JsonObjects,
				LanguageStyle: AiLanguageStyle.EnglishName,
				SupportsSummary: true,
				SupportsStreaming: true,
				MaxBatchSize: 20,
				MaxFolderChildren: 50,
				DefaultEndpointUrl: null,
				DefaultModel: null,
				BuiltInApiKey: null,
				BuiltInExpiresOn: null,
				Tuning: new AiRequestTuning()),

			["anthropic-messages"] = new(
				Id: "anthropic-messages",
				ApiType: AiApiType.AnthropicMessages,
				PromptStyle: AiPromptStyle.JsonObjects,
				LanguageStyle: AiLanguageStyle.EnglishName,
				SupportsSummary: true,
				SupportsStreaming: true,
				MaxBatchSize: 20,
				MaxFolderChildren: 50,
				DefaultEndpointUrl: null,
				DefaultModel: null,
				BuiltInApiKey: null,
				BuiltInExpiresOn: null,
				Tuning: new AiRequestTuning()),
		};

		/// <summary>
		/// Gets every preset.
		/// </summary>
		public static IReadOnlyList<AiServicePreset> All { get; } = PresetsById.Values.ToArray();

		/// <summary>
		/// Gets the preset a slot falls back to while its settings name a preset this build does not know.
		/// </summary>
		public static AiServicePreset Unknown { get; } = new(
			Id: string.Empty,
			ApiType: AiApiType.OpenAiCompatible,
			PromptStyle: AiPromptStyle.JsonObjects,
			LanguageStyle: AiLanguageStyle.EnglishName,
			SupportsSummary: false,
			SupportsStreaming: false,
			MaxBatchSize: 0,
			MaxFolderChildren: 0,
			DefaultEndpointUrl: null,
			DefaultModel: null,
			BuiltInApiKey: null,
			BuiltInExpiresOn: null,
			Tuning: new AiRequestTuning());

		/// <summary>
		/// Gets the preset with the given identifier, if it exists.
		/// </summary>
		/// <param name="id">The identifier of the preset.</param>
		/// <param name="preset">The preset, or null when no preset has the given identifier.</param>
		public static bool TryGet(string id, [NotNullWhen(true)] out AiServicePreset? preset)
			=> PresetsById.TryGetValue(id, out preset);

		/// <summary>
		/// Gets the preset with the given identifier.
		/// </summary>
		/// <param name="id">The identifier of the preset.</param>
		/// <exception cref="KeyNotFoundException">Thrown when no preset has the given identifier.</exception>
		public static AiServicePreset Get(string id) => PresetsById[id];
	}
}
