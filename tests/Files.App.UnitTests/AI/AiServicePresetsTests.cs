// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Enums;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiServicePresetsTests
	{
		[TestMethod]
		public void BuiltInPresets_HaveExpectedShape()
		{
			var translation = AiServicePresets.Get("tencent-hy-mt");

			Assert.AreEqual(AiApiType.OpenAiCompatible, translation.ApiType);
			Assert.AreEqual(AiPromptStyle.Delimited, translation.PromptStyle);
			Assert.AreEqual(AiLanguageStyle.ChineseName, translation.LanguageStyle);
			Assert.IsFalse(translation.SupportsSummary);
			Assert.IsTrue(translation.SupportsStreaming);
			Assert.AreEqual(20, translation.MaxBatchSize);
			Assert.AreEqual(0, translation.MaxFolderChildren);
			Assert.IsFalse(string.IsNullOrEmpty(translation.DefaultEndpointUrl));
			Assert.IsFalse(string.IsNullOrEmpty(translation.DefaultModel));
			Assert.IsFalse(string.IsNullOrEmpty(translation.BuiltInApiKey));
			Assert.IsNotNull(translation.BuiltInExpiresOn);

			var summary = AiServicePresets.Get("tencent-hy4-flash");

			Assert.AreEqual(AiApiType.OpenAiCompatible, summary.ApiType);
			Assert.AreEqual(AiPromptStyle.JsonObjects, summary.PromptStyle);
			Assert.AreEqual(AiLanguageStyle.EnglishName, summary.LanguageStyle);
			Assert.IsTrue(summary.SupportsSummary);
			Assert.IsTrue(summary.SupportsStreaming);
			Assert.AreEqual(50, summary.MaxFolderChildren);
			Assert.IsTrue(summary.Tuning.DisableThinking);
			Assert.IsFalse(string.IsNullOrEmpty(summary.DefaultEndpointUrl));
			Assert.IsFalse(string.IsNullOrEmpty(summary.DefaultModel));
			Assert.IsFalse(string.IsNullOrEmpty(summary.BuiltInApiKey));
			Assert.IsNotNull(summary.BuiltInExpiresOn);

			// The generic presets never carry a built-in key, so they cannot send anything without the user's own service.
			foreach (var generic in new[] { AiServicePresets.Get("openai-chat"), AiServicePresets.Get("anthropic-messages") })
			{
				Assert.IsNull(generic.BuiltInApiKey);
				Assert.IsNull(generic.BuiltInExpiresOn);
				Assert.IsTrue(generic.SupportsSummary);
				Assert.IsTrue(generic.SupportsStreaming);
			}
		}

		[TestMethod]
		public void Get_UnknownId_Throws()
			=> Assert.ThrowsExactly<KeyNotFoundException>(() => AiServicePresets.Get("unknown-preset"));

		[TestMethod]
		public void DelimitedPresets_DoNotSupportSummary()
		{
			// A delimited reply carries no summary field, so a preset that asked for one would read the wrong text.
			foreach (var preset in AiServicePresets.All.Where(preset => preset.PromptStyle is AiPromptStyle.Delimited))
				Assert.IsFalse(preset.SupportsSummary, $"The delimited preset '{preset.Id}' must not summarize.");
		}
	}
}
