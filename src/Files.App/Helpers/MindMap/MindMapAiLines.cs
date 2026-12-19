// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The translated-name and AI-summary lines shown below a mind map node's name.
	/// </summary>
	public static class MindMapAiLines
	{
		public static bool ShowsTranslation(ListedItem item, bool isMore)
			=> !isMore
				&& string.IsNullOrEmpty(item.TranslatedNameError)
				&& !string.IsNullOrWhiteSpace(item.TranslatedName)
				&& !string.Equals(item.TranslatedName.Trim(), item.ItemNameRaw?.Trim(), StringComparison.OrdinalIgnoreCase);

		public static bool ShowsSummary(ListedItem item, bool isMore)
			=> !isMore
				&& string.IsNullOrEmpty(item.AiSummaryError)
				&& !string.IsNullOrWhiteSpace(item.AiSummary);

		public static int LineCount(ListedItem item, bool isMore)
			=> 1 + (ShowsTranslation(item, isMore) ? 1 : 0) + (ShowsSummary(item, isMore) ? 1 : 0);

		public static double NodeHeight(MindMapZoomMetrics zoom, int lineCount)
			=> zoom.NodeHeight + (lineCount - 1) * (zoom.FontSize + 4);

		public static bool HasFailureToExplain(ListedItem item)
			=> !string.IsNullOrEmpty(item.TranslatedNameError) || !string.IsNullOrEmpty(item.AiSummaryError);
	}
}
