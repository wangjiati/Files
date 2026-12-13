// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Resolves each AI service slot from its preset, the values the user entered and the stored key.
	/// </summary>
	internal sealed class AiServiceResolver : IAiServiceResolver
	{
		private readonly IAiSettingsService _settings;
		private readonly IAiApiKeyStore _keyStore;
		private readonly TimeProvider _timeProvider;

		public AiServiceResolver(IAiSettingsService settings, IAiApiKeyStore keyStore)
			: this(settings, keyStore, TimeProvider.System)
		{
		}

		internal AiServiceResolver(IAiSettingsService settings, IAiApiKeyStore keyStore, TimeProvider timeProvider)
		{
			_settings = settings;
			_keyStore = keyStore;
			_timeProvider = timeProvider;
		}

		/// <inheritdoc/>
		public AiServiceConfig Resolve(AiServiceSlot slot)
		{
			var (ownSlot, preset, endpointUrl, modelName) = ResolveValues(slot);
			string apiKey = _keyStore.GetApiKey(ownSlot);
			bool isBuiltIn = false;

			// A built-in key must never reach an endpoint or a model the user chose.
			if (string.IsNullOrEmpty(apiKey)
				&& endpointUrl == preset.DefaultEndpointUrl
				&& modelName == preset.DefaultModel)
			{
				apiKey = preset.BuiltInApiKey ?? string.Empty;
				isBuiltIn = apiKey.Length > 0;
			}

			bool isExpired = isBuiltIn
				&& preset.BuiltInExpiresOn < DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

			return new AiServiceConfig(preset, endpointUrl, modelName, apiKey, isBuiltIn, isExpired);
		}

		/// <inheritdoc/>
		public bool IsAvailable(AiServiceSlot slot)
		{
			// The key is not read, so that checking a slot does not reach into the credential vault.
			var (_, _, endpointUrl, modelName) = ResolveValues(slot);

			return !string.IsNullOrWhiteSpace(endpointUrl) && !string.IsNullOrWhiteSpace(modelName);
		}

		private (AiServiceSlot Slot, AiServicePreset Preset, string EndpointUrl, string ModelName) ResolveValues(AiServiceSlot slot)
		{
			// A slot that shares the other service is resolved from the other slot's own values, so that two slots pointing at each other still resolve.
			AiServiceSlot ownSlot = UsesOtherService(slot) ? OtherSlot(slot) : slot;
			var preset = AiServicePresets.Get(GetPresetId(ownSlot));

			return (
				ownSlot,
				preset,
				GetUserValue(GetEndpointUrl(ownSlot), preset.DefaultEndpointUrl),
				GetUserValue(GetModelName(ownSlot), preset.DefaultModel));
		}

		private static string GetUserValue(string userValue, string? presetValue)
			=> string.IsNullOrWhiteSpace(userValue) ? presetValue ?? string.Empty : userValue;

		private static AiServiceSlot OtherSlot(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation ? AiServiceSlot.Summary : AiServiceSlot.Translation;

		private bool UsesOtherService(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation
				? _settings.TranslationUsesSummaryService
				: _settings.SummaryUsesTranslationService;

		private string GetPresetId(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation
				? _settings.TranslationPresetId
				: _settings.SummaryPresetId;

		private string GetEndpointUrl(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation
				? _settings.TranslationEndpointUrl
				: _settings.SummaryEndpointUrl;

		private string GetModelName(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation
				? _settings.TranslationModelName
				: _settings.SummaryModelName;
	}
}
