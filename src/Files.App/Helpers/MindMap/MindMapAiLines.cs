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

		/// <summary>
		/// How far below the name the translation and the summary of a node lie, each on the next line
		/// the node shows. A line the node does not show has no offset.
		/// </summary>
		public static (double Translation, double Summary) LineOffsets(MindMapZoomMetrics zoom, ListedItem item, bool isMore)
		{
			double lineHeight = zoom.FontSize + 4;
			bool showsTranslation = ShowsTranslation(item, isMore);

			return (
				Translation: showsTranslation ? lineHeight : 0,
				Summary: !ShowsSummary(item, isMore) ? 0 : (showsTranslation ? 2 : 1) * lineHeight);
		}

		/// <summary>
		/// Whether the translation or the summary a node shows holds the trimmed query, ignoring case.
		/// </summary>
		public static bool MatchesQuery(ListedItem item, bool isMore, string query)
		{
			var value = query.Trim();

			return (ShowsTranslation(item, isMore) && Holds(item.TranslatedName))
				|| (ShowsSummary(item, isMore) && Holds(item.AiSummary));

			bool Holds(string? text)
				=> text?.Contains(value, StringComparison.OrdinalIgnoreCase) ?? false;
		}
	}
}
