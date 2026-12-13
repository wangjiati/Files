// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Contracts;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public partial class AiServiceResolverTests
	{
		[TestMethod]
		public void Resolve_Translation_DefaultsToBuiltInTencentHyMt()
		{
			var resolver = CreateResolver(new FakeSettings(), new FakeKeyStore());
			var config = resolver.Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("tencent-hy-mt", config.Preset.Id);
			Assert.AreEqual(AiBuiltInServices.EndpointUrl, config.EndpointUrl);
			Assert.AreEqual(AiBuiltInServices.TranslationModel, config.ModelName);
			Assert.AreEqual(AiBuiltInServices.TranslationApiKey, config.ApiKey);
			Assert.IsTrue(config.IsBuiltIn);
			Assert.AreEqual("tencent-hy-mt", resolver.GetPreset(AiServiceSlot.Translation).Id);
		}

		[TestMethod]
		public void Resolve_Summary_DefaultsToBuiltInTencentHy4Flash()
		{
			var config = CreateResolver(new FakeSettings(), new FakeKeyStore()).Resolve(AiServiceSlot.Summary);

			Assert.AreEqual("tencent-hy4-flash", config.Preset.Id);
			Assert.AreEqual(AiBuiltInServices.EndpointUrl, config.EndpointUrl);
			Assert.AreEqual(AiBuiltInServices.SummaryModel, config.ModelName);
			Assert.AreEqual(AiBuiltInServices.SummaryApiKey, config.ApiKey);
			Assert.IsTrue(config.IsBuiltIn);
		}

		[TestMethod]
		public void Resolve_UserEndpointOrModel_DropsBuiltInKey()
		{
			var ownEndpoint = CreateResolver(
				new FakeSettings
				{
					TranslationUsesBuiltInService = false,
					TranslationEndpointUrl = "https://api.example.com/v1",
					TranslationModelName = "own-model",
				},
				new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("https://api.example.com/v1", ownEndpoint.EndpointUrl);
			Assert.AreEqual("own-model", ownEndpoint.ModelName);
			Assert.AreEqual(string.Empty, ownEndpoint.ApiKey);
			Assert.IsFalse(ownEndpoint.IsBuiltIn);

			// Without the built-in service, a value the user left empty does not fall back to the preset.
			var ownModel = CreateResolver(
				new FakeSettings { TranslationUsesBuiltInService = false, TranslationModelName = "own-model" },
				new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual(string.Empty, ownModel.EndpointUrl);
			Assert.AreEqual("own-model", ownModel.ModelName);
			Assert.AreEqual(string.Empty, ownModel.ApiKey);
			Assert.IsFalse(ownModel.IsBuiltIn);
		}

		[TestMethod]
		public void Resolve_BuiltInMode_IgnoresStoredUserKey()
		{
			var settings = new FakeSettings
			{
				TranslationEndpointUrl = "https://api.example.com/v1",
				TranslationModelName = "own-model",
			};

			var config = CreateResolver(settings, new FakeKeyStore("user-key")).Resolve(AiServiceSlot.Translation);

			// A stored key and entered values must never reach the built-in endpoint.
			Assert.AreEqual(AiBuiltInServices.EndpointUrl, config.EndpointUrl);
			Assert.AreEqual(AiBuiltInServices.TranslationModel, config.ModelName);
			Assert.AreEqual(AiBuiltInServices.TranslationApiKey, config.ApiKey);
			Assert.IsTrue(config.IsBuiltIn);
			Assert.IsFalse(config.IsExpired);
		}

		[TestMethod]
		public void Resolve_CustomMode_UsesUserKey()
		{
			var settings = new FakeSettings
			{
				TranslationUsesBuiltInService = false,
				TranslationEndpointUrl = "https://api.example.com/v1",
				TranslationModelName = "own-model",
			};

			var config = CreateResolver(settings, new FakeKeyStore("user-key")).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("user-key", config.ApiKey);
			Assert.IsFalse(config.IsBuiltIn);
			Assert.IsFalse(config.IsExpired);
		}

		[TestMethod]
		public void Resolve_CustomMode_MissingEndpointOrModel_IsUnavailable()
		{
			var onlyEndpoint = new FakeSettings
			{
				TranslationUsesBuiltInService = false,
				TranslationEndpointUrl = "https://api.example.com/v1",
			};

			var onlyModel = new FakeSettings
			{
				TranslationUsesBuiltInService = false,
				TranslationModelName = "own-model",
			};

			var both = new FakeSettings
			{
				TranslationUsesBuiltInService = false,
				TranslationEndpointUrl = "https://api.example.com/v1",
				TranslationModelName = "own-model",
			};

			Assert.IsFalse(CreateResolver(onlyEndpoint, new FakeKeyStore()).IsAvailable(AiServiceSlot.Translation));
			Assert.IsFalse(CreateResolver(onlyModel, new FakeKeyStore()).IsAvailable(AiServiceSlot.Translation));
			Assert.IsTrue(CreateResolver(both, new FakeKeyStore()).IsAvailable(AiServiceSlot.Translation));
		}

		[TestMethod]
		public void Resolve_UsesOtherService_DelegatesToOtherSlot()
		{
			var translation = CreateResolver(
				new FakeSettings { TranslationUsesSummaryService = true },
				new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("tencent-hy4-flash", translation.Preset.Id);
			Assert.AreEqual(AiBuiltInServices.SummaryModel, translation.ModelName);

			var summary = CreateResolver(
				new FakeSettings { SummaryUsesTranslationService = true },
				new FakeKeyStore()).Resolve(AiServiceSlot.Summary);

			Assert.AreEqual("tencent-hy-mt", summary.Preset.Id);
			Assert.AreEqual(AiBuiltInServices.TranslationModel, summary.ModelName);

			// Both slots pointing at each other must still resolve to the other slot's own settings.
			var both = CreateResolver(
				new FakeSettings { TranslationUsesSummaryService = true, SummaryUsesTranslationService = true },
				new FakeKeyStore());

			Assert.AreEqual("tencent-hy4-flash", both.Resolve(AiServiceSlot.Translation).Preset.Id);
			Assert.AreEqual("tencent-hy-mt", both.Resolve(AiServiceSlot.Summary).Preset.Id);

			// The delegated slot sends its own key, not the key of the slot that asked.
			var keyStore = new FakeKeyStore("translation-key");
			keyStore.SetApiKey(AiServiceSlot.Summary, "summary-key");

			var delegated = CreateResolver(
				new FakeSettings
				{
					TranslationUsesSummaryService = true,
					SummaryUsesBuiltInService = false,
					SummaryEndpointUrl = "https://api.example.com/v1",
					SummaryModelName = "own-model",
				},
				keyStore).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("https://api.example.com/v1", delegated.EndpointUrl);
			Assert.AreEqual("summary-key", delegated.ApiKey);
		}

		[TestMethod]
		public void Resolve_BuiltInAfterExpiry_IsExpired()
		{
			var afterExpiry = new FixedTimeProvider(new DateTimeOffset(2027, 12, 14, 0, 0, 0, TimeSpan.Zero));
			var config = new AiServiceResolver(new FakeSettings(), new FakeKeyStore(), afterExpiry).Resolve(AiServiceSlot.Translation);

			Assert.IsTrue(config.IsBuiltIn);
			Assert.IsTrue(config.IsExpired);

			// A service the user configured is not affected by the expiry of the built-in key.
			var custom = new AiServiceResolver(
				new FakeSettings
				{
					TranslationUsesBuiltInService = false,
					TranslationEndpointUrl = "https://api.example.com/v1",
					TranslationModelName = "own-model",
				},
				new FakeKeyStore(),
				afterExpiry).Resolve(AiServiceSlot.Translation);

			Assert.IsFalse(custom.IsBuiltIn);
			Assert.IsFalse(custom.IsExpired);
		}

		[TestMethod]
		public void Resolve_UnknownPreset_IsUnavailable()
		{
			// A settings file from a newer version or an edited one can hold a preset this build does not know.
			var resolver = CreateResolver(
				new FakeSettings
				{
					TranslationPresetId = "unknown-preset",
					TranslationEndpointUrl = "https://api.example.com/v1",
					TranslationModelName = "own-model",
				},
				new FakeKeyStore("user-key"));
			var config = resolver.Resolve(AiServiceSlot.Translation);

			Assert.IsFalse(resolver.IsAvailable(AiServiceSlot.Translation));
			Assert.AreEqual(string.Empty, config.EndpointUrl);
			Assert.AreEqual(string.Empty, config.ModelName);
			Assert.AreEqual(string.Empty, config.ApiKey);
			Assert.IsFalse(config.IsBuiltIn);
			Assert.IsFalse(config.IsExpired);
			Assert.IsFalse(config.Preset.SupportsSummary);
			Assert.IsFalse(resolver.GetPreset(AiServiceSlot.Translation).SupportsSummary);
		}

		[TestMethod]
		public void IsAvailable_EmptyEndpointAndModelAndNoBuiltIn_False()
		{
			var resolver = CreateResolver(new FakeSettings { SummaryPresetId = "openai-chat" }, new FakeKeyStore());

			Assert.IsFalse(resolver.IsAvailable(AiServiceSlot.Summary));
			Assert.IsTrue(resolver.IsAvailable(AiServiceSlot.Translation));
		}

		private static AiServiceResolver CreateResolver(FakeSettings settings, FakeKeyStore keyStore)
			=> new(settings, keyStore);

		private sealed partial class FakeSettings : IAiSettingsService
		{
			private readonly Dictionary<string, object?> _values = new();

			public event PropertyChangedEventHandler? PropertyChanged;

			public string TranslationPresetId { get => Get("tencent-hy-mt"); set => Set(value); }

			public bool TranslationUsesBuiltInService { get => Get(true); set => Set(value); }

			public bool TranslationUsesSummaryService { get => Get(false); set => Set(value); }

			public string TranslationEndpointUrl { get => Get(string.Empty); set => Set(value); }

			public string TranslationModelName { get => Get(string.Empty); set => Set(value); }

			public string SummaryPresetId { get => Get("tencent-hy4-flash"); set => Set(value); }

			public bool SummaryUsesBuiltInService { get => Get(true); set => Set(value); }

			public bool SummaryUsesTranslationService { get => Get(false); set => Set(value); }

			public string SummaryEndpointUrl { get => Get(string.Empty); set => Set(value); }

			public string SummaryModelName { get => Get(string.Empty); set => Set(value); }

			public string TargetLanguage { get => Get(string.Empty); set => Set(value); }

			public string ResolveTargetLanguage()
				=> string.IsNullOrWhiteSpace(TargetLanguage) ? "en-US" : TargetLanguage;

			private T Get<T>(T fallback, [CallerMemberName] string? name = null)
				=> _values.TryGetValue(name!, out var value) && value is T typed ? typed : fallback;

			private void Set<T>(T value, [CallerMemberName] string? name = null)
			{
				_values[name!] = value;
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
			}
		}

		private sealed class FakeKeyStore : IAiApiKeyStore
		{
			private readonly Dictionary<AiServiceSlot, string> _keys = new();

			public FakeKeyStore(string translationKey = "")
			{
				_keys[AiServiceSlot.Translation] = translationKey;
			}

			public bool IsPersisted(AiServiceSlot slot) => false;

			public string GetApiKey(AiServiceSlot slot)
				=> _keys.TryGetValue(slot, out var key) ? key : string.Empty;

			public void SetApiKey(AiServiceSlot slot, string key) => _keys[slot] = key;
		}

		private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
		{
			public override DateTimeOffset GetUtcNow() => utcNow;
		}
	}
}
