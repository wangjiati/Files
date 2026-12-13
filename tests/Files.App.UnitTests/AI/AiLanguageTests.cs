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
		public void ToLanguageName_ChineseStyle(string code, AiLanguageStyle style, string expected)
			=> Assert.AreEqual(expected, AiLanguage.ToLanguageName(code, style));

		[TestMethod]
		public void ToLanguageName_ChineseStyle_UnknownCode_FallsBackToNativeName()
		{
			// The table only holds the language codes without a region.
			Assert.AreEqual(
				CultureInfo.GetCultureInfo("en-US").NativeName,
				AiLanguage.ToLanguageName("en-US", AiLanguageStyle.ChineseName));
		}

		[TestMethod]
		public void ToLanguageName_EnglishStyle_UsesEnglishName()
			=> Assert.AreEqual(
				CultureInfo.GetCultureInfo("zh-CN").EnglishName,
				AiLanguage.ToLanguageName("zh-CN", AiLanguageStyle.EnglishName));
	}
}
