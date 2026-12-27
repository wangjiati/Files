// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Views.Layouts;
using System.Globalization;
using System.Text;

namespace Files.App.Helpers
{
	/// <summary>
	/// Writes the map a page was sent as an SVG picture, the way the page draws it: the lines of the
	/// map, the cards of the nodes with their icon, name and handle, in the colors of the theme.
	/// What the user did to the map, such as selecting or searching, is left out.
	/// </summary>
	internal static class MindMapSvgExporter
	{
		// How far the ends of a brace reach toward the children, as the page draws them
		private const double BraceHook = 8;

		/// <summary>
		/// The SVG of a map. <paramref name="iconUrls"/> holds the icons by the key the nodes name
		/// them with, and the fitting callbacks trim each line to its own available width.
		/// </summary>
		public static string Export(
			MapMessage map,
			IReadOnlyDictionary<string, string> iconUrls,
			Func<MapNode, string> fitName,
			Func<MapNode, string>? fitTranslation = null,
			Func<MapNode, string>? fitSummary = null,
			Func<MapPropertyLine, string>? fitProperty = null)
		{
			var theme = map.Theme;
			var style = map.Style;
			var metrics = map.Metrics;
			var builder = new StringBuilder();

			builder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
			builder.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Number(map.Width)}\" height=\"{Number(map.Height)}\" viewBox=\"0 0 {Number(map.Width)} {Number(map.Height)}\">\n");
			builder.Append($"<rect width=\"100%\" height=\"100%\" fill=\"{theme.Background}\" />\n");

			builder.Append($"<g fill=\"none\" stroke-width=\"{Number(style.ConnectorWidth)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\">\n");

			foreach (var edge in map.Edges)
				builder.Append($"<path stroke=\"{edge.Color}\" d=\"{PathOf(edge)}\" />\n");

			builder.Append("</g>\n");

			// The times of a timeline, each in the middle of its box, in the font of the map two pixels
			// smaller and fainter, and aligned to the right edge of its box where it ends at the axis.
			// They are written before the cards, as the page draws them, so that a card covers a time
			if (map.Labels is not null)
			{
				foreach (var label in map.Labels)
				{
					builder.Append("<text")
						.Append($" x=\"{Number(label.End ? label.X + label.W : label.X)}\" y=\"{Number(label.Y + label.H / 2)}\"")
						.Append($" font-family=\"{Escape(map.Font)}\" font-size=\"{Number(metrics.FontSize - 2)}\" font-weight=\"400\"")
						.Append($" fill=\"{theme.Text}\" fill-opacity=\"0.7\"")
						.Append(label.End ? " text-anchor=\"end\"" : string.Empty)
						.Append(" dominant-baseline=\"middle\">")
						.Append(Escape(label.Text))
						.Append("</text>\n");
				}
			}

			foreach (var node in map.Nodes)
			{
				if (node.Fill is not null || node.Stroke is not null)
				{
					builder.Append("<rect")
						.Append($" x=\"{Number(node.X + 0.5)}\" y=\"{Number(node.Y + 0.5)}\"")
						.Append($" width=\"{Number(node.W - 1)}\" height=\"{Number(node.H - 1)}\"")
						.Append($" rx=\"{Number(style.CornerRadius)}\"")
						.Append($" fill=\"{node.Fill ?? "none"}\"")
						.Append($" stroke=\"{node.Stroke ?? "none"}\"")
						.Append($" stroke-width=\"{Number(style.BorderWidth)}\" />\n");
				}

				if (iconUrls.TryGetValue(node.Icon, out var icon))
				{
					builder.Append("<image")
						.Append($" x=\"{Number(node.IconX)}\" y=\"{Number(node.IconY)}\"")
						.Append($" width=\"{Number(metrics.IconSize)}\" height=\"{Number(metrics.IconSize)}\"")
						.Append($" href=\"{icon}\" />\n");
				}

				var size = metrics.FontSize + (node.Level == 1 ? 1 : 0);
				var weight = node.Level == 1 ? 700 : node.Folder ? 600 : 400;

				if (node.Upright)
				{
					// One character below the other, the way the page writes a name on an upright card
					var lineHeight = metrics.FontSize + 4;
					var lines = Math.Max(1, (int)Math.Floor(node.NameH / lineHeight));
					var characters = node.Name.ToCharArray();
					var text = characters.Length > lines ? new string(characters, 0, lines - 1) + "…" : node.Name;
					var y = node.NameY + lineHeight / 2;

					foreach (var character in text)
					{
						builder.Append("<text")
							.Append($" x=\"{Number(node.NameX + node.NameW / 2)}\" y=\"{Number(y)}\"")
							.Append($" font-family=\"{Escape(map.Font)}\" font-size=\"{Number(size)}\" font-weight=\"{weight}\"")
							.Append($" fill=\"{node.TextColor}\" text-anchor=\"middle\" dominant-baseline=\"middle\">")
							.Append(Escape(character.ToString()))
							.Append("</text>\n");

						y += lineHeight;
					}
				}
				else
				{
					builder.Append("<text")
						.Append($" x=\"{Number(node.NameX)}\" y=\"{Number(node.NameY + metrics.NodeHeight / 2 + 1)}\"")
						.Append($" font-family=\"{Escape(map.Font)}\" font-size=\"{Number(size)}\" font-weight=\"{weight}\"")
						.Append($" fill=\"{node.TextColor}\" dominant-baseline=\"middle\">")
						.Append(Escape(fitName(node)))
						.Append("</text>\n");

					// The lines below the name, where the page put them
					if (node.Translation is { Length: > 0 } translation)
					{
						builder.Append("<text")
							.Append($" x=\"{Number(node.NameX)}\" y=\"{Number(node.TranslationY + 1)}\"")
							.Append($" font-family=\"{Escape(map.TranslationFont)}\" font-size=\"{Number(metrics.FontSize)}\" font-weight=\"400\"")
							.Append($" fill=\"{node.TextColor}\" dominant-baseline=\"middle\">")
							.Append(Escape(fitTranslation?.Invoke(node) ?? translation))
							.Append("</text>\n");
					}

					if (node.Summary is { Length: > 0 } summary)
					{
						AppendDetail(node.NameX, node.SummaryY, fitSummary?.Invoke(node) ?? summary);
					}

					if (node.Properties is { } properties)
					{
						foreach (var line in properties)
							AppendDetail(line.X, line.Y, fitProperty?.Invoke(line) ?? line.Text);
					}

					void AppendDetail(double x, double y, string text)
					{
						builder.Append("<text")
							.Append($" x=\"{Number(x)}\" y=\"{Number(y + 1)}\"")
							.Append($" font-family=\"{Escape(map.Font)}\" font-size=\"{Number(metrics.FontSize - 2)}\" font-weight=\"400\"")
							.Append($" fill=\"{node.TextColor}\" fill-opacity=\"0.7\" dominant-baseline=\"middle\">")
							.Append(Escape(text))
							.Append("</text>\n");
					}
				}

				if (node.Handle)
					builder.Append(HandleOf(node, node.HandleX, pointsLeft: false, theme));

				if (node.HandleLeft)
					builder.Append(HandleOf(node, node.HandleLeftX, pointsLeft: true, theme));
			}

			builder.Append("</svg>\n");

			return builder.ToString();
		}

		// The handle of a node at the x of its box: a round box of 22 with a ring while the folder
		// loads, and a chevron that points down at an expanded folder. At a folded one it points the
		// way the children of the node lie: right at the right edge of the card, left at its left edge.
		private static string HandleOf(MapNode node, double x, bool pointsLeft, MindMapPalette theme)
		{
			var center = x + 11;
			var handleMiddle = node.HandleY + 11;

			var builder = new StringBuilder();

			builder.Append("<rect")
				.Append($" x=\"{Number(x + 0.5)}\" y=\"{Number(node.HandleY + 0.5)}\"")
				.Append(" width=\"21\" height=\"21\" rx=\"11\"")
				.Append($" fill=\"{theme.Handle}\" stroke=\"{theme.HandleStroke}\" stroke-width=\"1\" />\n");

			if (node.Loading)
			{
				builder.Append($"<circle cx=\"{Number(center)}\" cy=\"{Number(handleMiddle)}\" r=\"5\" fill=\"none\" stroke=\"{theme.Text}\" stroke-width=\"1.5\" />\n");
			}
			else
			{
				// The chevron of the handle, which points down at an expanded folder, and at a folded one the way the children lie
				var points = node.Expanded
					? $"M {Number(center - 4)} {Number(handleMiddle - 2)} L {Number(center)} {Number(handleMiddle + 2.5)} L {Number(center + 4)} {Number(handleMiddle - 2)}"
					: pointsLeft
						? $"M {Number(center + 2)} {Number(handleMiddle - 4)} L {Number(center - 2.5)} {Number(handleMiddle)} L {Number(center + 2)} {Number(handleMiddle + 4)}"
						: $"M {Number(center - 2)} {Number(handleMiddle - 4)} L {Number(center + 2.5)} {Number(handleMiddle)} L {Number(center - 2)} {Number(handleMiddle + 4)}";

				builder.Append($"<path d=\"{points}\" fill=\"none\" stroke=\"{theme.Text}\" stroke-width=\"1.5\" />\n");
			}

			return builder.ToString();
		}

		// The way the page draws a line: a curve between two points, a polyline through its points, or
		// a brace that spans a group of children
		private static string PathOf(MapEdge edge)
		{
			var points = edge.Points;

			if (edge.Kind == "curve")
			{
				var x1 = points[0];
				var y1 = points[1];
				var x2 = points[2];
				var y2 = points[3];
				var middle = (x1 + x2) / 2;

				return $"M {Number(x1)} {Number(y1)} C {Number(middle)} {Number(y1)} {Number(middle)} {Number(y2)} {Number(x2)} {Number(y2)}";
			}

			if (edge.Kind == "brace")
			{
				var x = points[0];
				var top = points[1];
				var bottom = points[2];
				var tipX = points[3];
				var span = bottom - top;

				// A group of one child has no height to span
				if (span < 12)
					return $"M {Number(tipX)} {Number(top)} L {Number(x + BraceHook)} {Number(top)}";

				var middle = (top + bottom) / 2;
				var corner = Math.Min(8, span / 4);
				var tip = Math.Min(5, span / 8);
				var arm = Math.Max(tip + 1, Math.Min(16, span / 4));

				// The ends reach toward the children, the middle points at the parent, and every turn is rounded
				return $"M {Number(x + BraceHook)} {Number(top)}"
					+ $" Q {Number(x)} {Number(top)} {Number(x)} {Number(top + corner)}"
					+ $" L {Number(x)} {Number(middle - arm)}"
					+ $" Q {Number(x)} {Number(middle - tip)} {Number(tipX + tip)} {Number(middle - tip)}"
					+ $" C {Number(tipX - tip / 3)} {Number(middle - tip)} {Number(tipX - tip / 3)} {Number(middle + tip)} {Number(tipX + tip)} {Number(middle + tip)}"
					+ $" Q {Number(x)} {Number(middle + tip)} {Number(x)} {Number(middle + arm)}"
					+ $" L {Number(x)} {Number(bottom - corner)}"
					+ $" Q {Number(x)} {Number(bottom)} {Number(x + BraceHook)} {Number(bottom)}";
			}

			var builder = new StringBuilder();

			for (var i = 0; i + 1 < points.Length; i += 2)
				builder.Append(i == 0 ? "M " : " L ").Append(Number(points[i])).Append(' ').Append(Number(points[i + 1]));

			return builder.ToString();
		}

		private static string Number(double value)
			=> value.ToString("0.##", CultureInfo.InvariantCulture);

		private static string Escape(string text)
			=> text
				.Replace("&", "&amp;", StringComparison.Ordinal)
				.Replace("<", "&lt;", StringComparison.Ordinal)
				.Replace(">", "&gt;", StringComparison.Ordinal)
				.Replace("\"", "&quot;", StringComparison.Ordinal);
	}
}
