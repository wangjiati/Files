// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;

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
		public AiServicePreset GetPreset(AiServiceSlot slot)
			=> TryGetPreset(GetOwnSlot(slot), out var preset) ? preset : AiServicePresets.Unknown;

		/// <inheritdoc/>
		public AiServiceConfig Resolve(AiServiceSlot slot)
		{
			AiServiceSlot ownSlot = GetOwnSlot(slot);

			// A settings file from a newer version or an edited one can hold a preset this build does not know, which leaves the slot unusable.
			if (!TryGetPreset(ownSlot, out var preset))
				return new AiServiceConfig(AiServicePresets.Unknown, string.Empty, string.Empty, string.Empty, false, false);

			if (UsesBuiltInService(ownSlot, preset))
			{
				// The stored key and the entered values are ignored, so that they cannot reach the built-in endpoint.
				return new AiServiceConfig(
					preset,
					preset.DefaultEndpointUrl ?? string.Empty,
					preset.DefaultModel ?? string.Empty,
					preset.BuiltInApiKey ?? string.Empty,
					IsBuiltIn: true,
					IsExpired: preset.BuiltInExpiresOn < DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime));
			}

			// A service the user configured is never replaced by the defaults of the preset.
			return new AiServiceConfig(
				preset,
				GetEndpointUrl(ownSlot),
				GetModelName(ownSlot),
				_keyStore.GetApiKey(ownSlot),
				IsBuiltIn: false,
				IsExpired: false);
		}

		/// <inheritdoc/>
		public bool IsAvailable(AiServiceSlot slot)
		{
			AiServiceSlot ownSlot = GetOwnSlot(slot);

			if (!TryGetPreset(ownSlot, out var preset))
				return false;

			// The key is not read, so that checking a slot does not reach into the credential vault.
			if (UsesBuiltInService(ownSlot, preset))
				return true;

			return !string.IsNullOrWhiteSpace(GetEndpointUrl(ownSlot)) && !string.IsNullOrWhiteSpace(GetModelName(ownSlot));
		}

		private bool TryGetPreset(AiServiceSlot slot, [NotNullWhen(true)] out AiServicePreset? preset)
			=> AiServicePresets.TryGet(GetPresetId(slot), out preset);

		private static bool HasBuiltInService(AiServicePreset preset)
			=> !string.IsNullOrEmpty(preset.DefaultEndpointUrl)
				&& !string.IsNullOrEmpty(preset.DefaultModel)
				&& !string.IsNullOrEmpty(preset.BuiltInApiKey);

		// A slot that shares the other service is resolved from the other slot's own values, so that two slots pointing at each other still resolve.
		private AiServiceSlot GetOwnSlot(AiServiceSlot slot)
			=> UsesOtherService(slot) ? OtherSlot(slot) : slot;

		private static AiServiceSlot OtherSlot(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation ? AiServiceSlot.Summary : AiServiceSlot.Translation;

		private bool UsesOtherService(AiServiceSlot slot)
			=> slot is AiServiceSlot.Translation
				? _settings.TranslationUsesSummaryService
				: _settings.SummaryUsesTranslationService;

		private bool UsesBuiltInService(AiServiceSlot slot, AiServicePreset preset)
		{
			bool isTurnedOn = slot is AiServiceSlot.Translation
				? _settings.TranslationUsesBuiltInService
				: _settings.SummaryUsesBuiltInService;

			return isTurnedOn && HasBuiltInService(preset);
		}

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
