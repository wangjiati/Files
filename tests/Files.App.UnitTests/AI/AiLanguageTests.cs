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
		[DataRow("zh-CN", "中文")]
		[DataRow("en", "英语")]
		[DataRow("ja", "日语")]
		[DataRow("en-US", "英语")]
		[DataRow("ja-JP", "日语")]
		[DataRow("zh-Hans", "中文")]
		[DataRow("zh-Hant", "繁体中文")]
		public void ToLanguageName_ChineseStyle(string code, string expected)
			=> Assert.AreEqual(expected, AiLanguage.ToLanguageName(code, AiLanguageStyle.ChineseName));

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
