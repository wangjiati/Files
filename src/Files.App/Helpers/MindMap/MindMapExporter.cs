// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Text;

namespace Files.App.Helpers
{
	/// <summary>
	/// Writes the nodes a mind map draws as Markdown.
	/// </summary>
	public static class MindMapExporter
	{
		private const int MaxHeadingLevel = 6;

		/// <summary>
		/// The Markdown of the nodes the tree draws. The root is a level-one heading and every level
		/// below it adds a heading level; nodes deeper than six headings are list items indented by
		/// two spaces per level. With <paramref name="includeAiLines"/>, a node that shows a
		/// translated name or an AI summary gets a quote line for each below its own line, at the
		/// left margin under a heading and lined up with the text of a list item. The complete
		/// property values follow in selection order, independent of their positions on the card.
		/// </summary>
		public static string ExportMarkdown(MindMapTree tree, bool includeAiLines = false,
			Func<MindMapNode, IReadOnlyList<string>>? getPropertyTexts = null)
		{
			var builder = new StringBuilder();

			foreach (var node in tree.Visible)
			{
				if (node.IsMore)
					continue;

				builder.Append(FormatLine(node));
				builder.Append('\n');

				if (includeAiLines && MindMapAiLines.ShowsTranslation(node.Item, node.IsMore))
					builder.Append(FormatQuoteLine(node, node.Item.TranslatedName)).Append('\n');

				if (includeAiLines && MindMapAiLines.ShowsSummary(node.Item, node.IsMore))
					builder.Append(FormatQuoteLine(node, node.Item.AiSummary)).Append('\n');

				if (getPropertyTexts is not null)
				{
					foreach (var text in getPropertyTexts(node))
						builder.Append(FormatQuoteLine(node, EscapeProperty(text))).Append('\n');
				}
			}

			return builder.ToString();
		}

		private static string EscapeProperty(string text)
		{
			var escaped = new StringBuilder(text.Length);
			foreach (var c in text)
			{
				if (c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '&' or '#' or '|' or '~')
					escaped.Append('\\');

				escaped.Append(c);
			}

			return escaped.ToString();
		}

		private static string FormatLine(MindMapNode node)
			=> node.Level <= MaxHeadingLevel
				? $"{new string('#', node.Level)} {node.Name}"
				: $"{new string(' ', (node.Level - MaxHeadingLevel) * 2)}- {node.Name}";

		// A quote line starts at the left margin under a heading, and under a list item it starts
		// where the text of the item does: the indent of the item and the two characters of its dash
		private static string FormatQuoteLine(MindMapNode node, string? text)
		{
			// A line break of the text would end the quote line here and drop what follows out of the list
			text = text?.Replace('\r', ' ').Replace('\n', ' ');

			return node.Level <= MaxHeadingLevel
				? $"> {text}"
				: $"{new string(' ', (node.Level - MaxHeadingLevel) * 2 + 2)}> {text}";
		}
	}
}
