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
		/// two spaces per level. Lines end with a line feed, the last one included.
		/// </summary>
		public static string ExportMarkdown(MindMapTree tree)
		{
			var builder = new StringBuilder();

			foreach (var node in tree.Visible)
			{
				if (node.IsMoreFiles)
					continue;

				builder.Append(FormatLine(node));
				builder.Append('\n');
			}

			return builder.ToString();
		}

		private static string FormatLine(MindMapNode node)
			=> node.Level <= MaxHeadingLevel
				? $"{new string('#', node.Level)} {node.Name}"
				: $"{new string(' ', (node.Level - MaxHeadingLevel) * 2)}- {node.Name}";
	}
}
