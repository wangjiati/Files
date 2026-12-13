// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiLanguageTests
	{
		[TestMethod]
		[DataRow("zh-CN", AiLanguageStyle.ChineseName, "中文")]
		[DataRow("en", AiLanguageStyle.ChineseName, "英语")]
		[DataRow("ja", AiLanguageStyle.ChineseName, "日语")]
		[DataRow("en-US", AiLanguageStyle.ChineseName, "英语")]
		[DataRow("ja-JP", AiLanguageStyle.ChineseName, "日语")]
		[DataRow("zh-Hans", AiLanguageStyle.ChineseName, "中文")]
		[DataRow("zh-Hant", AiLanguageStyle.ChineseName, "繁体中文")]
		public void ToLanguageName_ChineseStyle(string code, AiLanguageStyle style, string expected)
			=> Assert.AreEqual(expected, AiLanguage.ToLanguageName(code, style));

		[TestMethod]
		public void ToLanguageName_ChineseStyle_UnknownCode_FallsBackToNativeName()
		{
			// The table only holds the languages the settings page offers.
			Assert.AreEqual(
				CultureInfo.GetCultureInfo("nl-NL").NativeName,
				AiLanguage.ToLanguageName("nl-NL", AiLanguageStyle.ChineseName));
		}

		[TestMethod]
		public void ToLanguageName_EnglishStyle_UsesEnglishName()
			=> Assert.AreEqual(
				CultureInfo.GetCultureInfo("zh-CN").EnglishName,
				AiLanguage.ToLanguageName("zh-CN", AiLanguageStyle.EnglishName));
	}
}
