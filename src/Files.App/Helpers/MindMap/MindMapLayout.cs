// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// Where one visible node is drawn. <see cref="CenterY"/> is the middle of the node's row,
	/// the point its edges connect to. The parent is null for the root.
	/// </summary>
	public sealed record MindMapNodeLayout(
		MindMapNode Node, MindMapNode? Parent, double X, double Y, double CenterY, double Width, double Height);

	/// <summary>
	/// The line from the right edge of a child's parent to the left edge of the child.
	/// </summary>
	public sealed record MindMapEdge(MindMapNode Child, double X1, double Y1, double X2, double Y2);

	/// <summary>
	/// The result of <see cref="MindMapLayout.Arrange"/>. <see cref="Nodes"/> has one entry per
	/// visible node, in the order of <see cref="MindMapTree.Visible"/>.
	/// </summary>
	public sealed record MindMapLayoutResult(
		IReadOnlyList<MindMapNodeLayout> Nodes, IReadOnlyList<MindMapEdge> Edges, double Width, double Height, int LeafCount);

	/// <summary>
	/// Places the visible nodes of a tree from left to right: one column per level, every leaf
	/// on a row of its own, a parent on the middle between its first and last shown child.
	/// </summary>
	public static class MindMapLayout
	{
		private const double MinNodeWidth = 40;

		/// <summary>
		/// Lays the tree out in one zoom step. <paramref name="naturalWidth"/> measures a node by
		/// its text; the width ends up between the column limits of the step. With
		/// <paramref name="rootAtTop"/> the root takes the row of its first child instead of the
		/// middle between its children. The tree must not change while the call runs, and it is
		/// read on the thread that owns it.
		/// </summary>
		public static MindMapLayoutResult Arrange(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, bool rootAtTop)
		{
			var visible = tree.Visible;

			// The widest node of a level sets the width of its column
			var columnMax = new double[visible.Max(n => n.Level) + 1];
			var widths = new double[visible.Count];
			for (var i = 0; i < visible.Count; i++)
			{
				// Half rounds up, not to even
				var rounded = Math.Round(naturalWidth(visible[i]), MidpointRounding.AwayFromZero);
				widths[i] = Math.Clamp(Math.Max(MinNodeWidth, rounded), zoom.MinColumnWidth, zoom.MaxColumnWidth);
				columnMax[visible[i].Level] = Math.Max(columnMax[visible[i].Level], widths[i]);
			}

			// A column starts after the widest node of the level before it
			var columnX = new double[columnMax.Length];
			columnX[1] = zoom.Padding;
			for (var level = 2; level < columnX.Length; level++)
				columnX[level] = columnX[level - 1] + columnMax[level - 1] + zoom.ColumnGap;

			// Pre-order: leaves take consecutive rows
			var shownChildren = new IReadOnlyList<MindMapNode>[visible.Count];
			var centerY = new double[visible.Count];
			var leafCount = 0;
			for (var i = 0; i < visible.Count; i++)
			{
				shownChildren[i] = tree.GetShownChildren(visible[i]);
				if (shownChildren[i].Count == 0)
					centerY[i] = zoom.Padding + leafCount++ * zoom.RowHeight + zoom.RowHeight / 2;
			}

			// Reverse pre-order, so children are placed before their parents:
			// a parent takes the middle between its first and last shown child
			for (var i = visible.Count - 1; i >= 0; i--)
			{
				var children = shownChildren[i];
				if (children.Count > 0)
					centerY[i] = (centerY[children[0].Index] + centerY[children[^1].Index]) / 2;
			}

			if (rootAtTop && shownChildren[0].Count > 0)
				centerY[0] = centerY[shownChildren[0][0].Index];

			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count - 1);
			var right = 0.0;
			for (var i = 0; i < visible.Count; i++)
			{
				var node = visible[i];
				var x = columnX[node.Level];
				var y = Math.Round(centerY[i] - zoom.NodeHeight / 2, MidpointRounding.AwayFromZero);
				nodes[i] = new MindMapNodeLayout(node, node.Parent, x, y, centerY[i], widths[i], zoom.NodeHeight);
				right = Math.Max(right, x + widths[i]);

				// Only a node whose parent is drawn gets an edge; the root has none
				if (node.Parent is { Index: >= 0 } parent)
				{
					var parentLayout = nodes[parent.Index];
					edges.Add(new MindMapEdge(node, parentLayout.X + parentLayout.Width, parentLayout.CenterY, x, nodes[i].CenterY));
				}
			}

			var width = right + zoom.Padding;
			var height = zoom.Padding * 2 + Math.Max(1, leafCount) * zoom.RowHeight;

			return new MindMapLayoutResult(nodes, edges, width, height, leafCount);
		}
	}
}
