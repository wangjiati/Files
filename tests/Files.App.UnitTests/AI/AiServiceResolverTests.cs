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
			var config = CreateResolver(new FakeSettings(), new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("tencent-hy-mt", config.Preset.Id);
			Assert.AreEqual(AiBuiltInServices.EndpointUrl, config.EndpointUrl);
			Assert.AreEqual(AiBuiltInServices.TranslationModel, config.ModelName);
			Assert.AreEqual(AiBuiltInServices.TranslationApiKey, config.ApiKey);
			Assert.IsTrue(config.IsBuiltIn);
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
				new FakeSettings { TranslationEndpointUrl = "https://api.example.com/v1" },
				new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("https://api.example.com/v1", ownEndpoint.EndpointUrl);
			Assert.AreEqual(string.Empty, ownEndpoint.ApiKey);
			Assert.IsFalse(ownEndpoint.IsBuiltIn);

			var ownModel = CreateResolver(
				new FakeSettings { TranslationModelName = "own-model" },
				new FakeKeyStore()).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("own-model", ownModel.ModelName);
			Assert.AreEqual(string.Empty, ownModel.ApiKey);
			Assert.IsFalse(ownModel.IsBuiltIn);
		}

		[TestMethod]
		public void Resolve_UserKey_OverridesBuiltInKey()
		{
			var config = CreateResolver(new FakeSettings(), new FakeKeyStore("user-key")).Resolve(AiServiceSlot.Translation);

			Assert.AreEqual("user-key", config.ApiKey);
			Assert.IsFalse(config.IsBuiltIn);
			Assert.IsFalse(config.IsExpired);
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
		}

		[TestMethod]
		public void Resolve_BuiltInAfterExpiry_IsExpired()
		{
			var resolver = new AiServiceResolver(
				new FakeSettings(),
				new FakeKeyStore(),
				new FixedTimeProvider(new DateTimeOffset(2027, 12, 14, 0, 0, 0, TimeSpan.Zero)));

			var config = resolver.Resolve(AiServiceSlot.Translation);

			Assert.IsTrue(config.IsBuiltIn);
			Assert.IsTrue(config.IsExpired);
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

			public bool TranslationUsesSummaryService { get => Get(false); set => Set(value); }

			public string TranslationEndpointUrl { get => Get(string.Empty); set => Set(value); }

			public string TranslationModelName { get => Get(string.Empty); set => Set(value); }

			public string SummaryPresetId { get => Get("tencent-hy4-flash"); set => Set(value); }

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
