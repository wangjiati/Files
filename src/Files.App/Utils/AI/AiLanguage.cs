// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Globalization;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Writes the name of the language an AI service replies in.
	/// </summary>
	internal static class AiLanguage
	{
		// The codes of the languages the settings page offers, so that a Chinese prompt does not depend on the names the system uses.
		private static readonly Dictionary<string, string> ChineseNames = new(StringComparer.OrdinalIgnoreCase)
		{
			["zh-CN"] = "中文",
			["zh-TW"] = "繁体中文",
			["en"] = "英语",
			["ja"] = "日语",
			["ko"] = "韩语",
			["de"] = "德语",
			["fr"] = "法语",
			["es"] = "西班牙语",
			["ru"] = "俄语",
			["pt"] = "葡萄牙语",
			["it"] = "意大利语",
			["ar"] = "阿拉伯语",
		};

		/// <summary>
		/// Gets the name of the language with the given code.
		/// </summary>
		/// <param name="code">The language code, or an empty value to follow the interface language.</param>
		/// <param name="style">The way the name is written.</param>
		public static string ToLanguageName(string? code, AiLanguageStyle style)
		{
			if (string.IsNullOrWhiteSpace(code))
				code = CultureInfo.CurrentUICulture.Name;

			if (style is AiLanguageStyle.ChineseName && ChineseNames.TryGetValue(code, out var name))
				return name;

			try
			{
				var culture = CultureInfo.GetCultureInfo(code);

				return style is AiLanguageStyle.ChineseName ? culture.NativeName : culture.EnglishName;
			}
			catch (CultureNotFoundException)
			{
				return code;
			}
		}
	}
}
