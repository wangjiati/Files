// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.App.Views.Layouts;

namespace Files.App.Helpers
{
	internal readonly record struct MindMapPropertyField(string Text, MindMapPropertyPosition Position, double Width);

	// Coordinates are relative to the content area inside the node's padding and handles.
	internal sealed record MindMapPropertyLayout(
		double Width, double Height, double NameX, double NameY, double NameWidth, MapPropertyLine[] Lines)
	{
		private const double Gap = 12;
		private const double MinNameWidth = 72;
		private const double MinSideWidth = 56;

		public static MindMapPropertyLayout Arrange(
			IReadOnlyList<MindMapPropertyField> fields, double nameWidth, double nameHeight, double maxWidth, MindMapZoomMetrics metrics)
		{
			double left = 0, right = 0, across = 0;
			int topCount = 0, leftCount = 0, rightCount = 0;

			foreach (var field in fields)
			{
				switch (field.Position)
				{
					case MindMapPropertyPosition.Left:
						left = Math.Max(left, field.Width);
						leftCount++;
						break;
					case MindMapPropertyPosition.Right:
						right = Math.Max(right, field.Width);
						rightCount++;
						break;
					default:
						across = Math.Max(across, field.Width);
						if (field.Position == MindMapPropertyPosition.Top)
							topCount++;
						break;
				}
			}

			var sides = (leftCount > 0 ? 1 : 0) + (rightCount > 0 ? 1 : 0);
			var stacked = maxWidth < MinNameWidth + sides * (MinSideWidth + Gap);
			if (stacked)
			{
				across = Math.Max(across, Math.Max(left, right));
				left = right = 0;
				leftCount = rightCount = sides = 0;
			}

			var width = Math.Min(maxWidth, Math.Ceiling(Math.Max(across, left + right + nameWidth + Gap * sides)));
			var room = width - Gap * sides;
			if (sides > 0)
			{
				// Reserve space for every column before a long value can consume its neighbours.
				var name = Math.Min(nameWidth, Math.Max(MinNameWidth, room / (sides + 1)));
				var available = room - name;
				if (left + right > available)
				{
					left = Math.Min(left, Math.Max(available - right, available / sides));
					right = Math.Min(right, available - left);
				}
			}

			var lineHeight = metrics.FontSize + 4;
			var middleHeight = Math.Max(nameHeight, metrics.NodeHeight + (Math.Max(leftCount, rightCount) - 1) * lineHeight);
			var height = middleHeight + (fields.Count - leftCount - rightCount) * lineHeight;
			var center = topCount * lineHeight + middleHeight / 2;
			var topY = metrics.NodeHeight / 2;
			var bottomY = center + middleHeight / 2 + lineHeight - metrics.NodeHeight / 2;
			var leftY = center - (leftCount - 1) * lineHeight / 2;
			var rightY = center - (rightCount - 1) * lineHeight / 2;

			var lines = new MapPropertyLine[fields.Count];
			for (var i = 0; i < fields.Count; i++)
			{
				var field = fields[i];
				lines[i] = field.Position switch
				{
					MindMapPropertyPosition.Top => new(field.Text, 0, Next(ref topY), width),
					MindMapPropertyPosition.Left when !stacked => new(field.Text, 0, Next(ref leftY), left),
					MindMapPropertyPosition.Right when !stacked => new(field.Text, width - right, Next(ref rightY), right),
					_ => new(field.Text, 0, Next(ref bottomY), width),
				};
			}

			return new(width, height, leftCount > 0 ? left + Gap : 0, center - nameHeight / 2, room - left - right, lines);

			double Next(ref double y)
			{
				var current = y;
				y += lineHeight;
				return current;
			}
		}
	}
}
