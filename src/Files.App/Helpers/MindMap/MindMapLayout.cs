// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// Where one visible node is drawn. <see cref="CenterX"/> and <see cref="CenterY"/> are the middle
	/// of the node's card, the point its edges connect to. The parent is null for the root.
	/// </summary>
	public sealed record MindMapNodeLayout(
		MindMapNode Node, MindMapNode? Parent, double X, double Y, double CenterY, double Width, double Height, double CenterX);

	/// <summary>
	/// How an edge is drawn.
	/// </summary>
	public enum MindMapEdgeKind
	{
		/// <summary>
		/// A curve from the first point to the second one.
		/// </summary>
		Curve,

		/// <summary>
		/// Straight segments through <see cref="MindMapEdge.Points"/>, which holds x and y in turn.
		/// </summary>
		Polyline,

		/// <summary>
		/// A brace that spans a group of children: <see cref="MindMapEdge.Points"/> holds the x of the
		/// brace, the y of its top and of its bottom, and the x of its tip.
		/// </summary>
		Brace,
	}

	/// <summary>
	/// A line of the map. <see cref="Child"/> is the node the line belongs to, which is the parent
	/// itself for a line that joins a whole group of children. X1 and Y1 are where the line starts and
	/// X2 and Y2 where it ends; a line of another kind than <see cref="MindMapEdgeKind.Curve"/> is
	/// drawn through <see cref="Points"/>.
	/// </summary>
	public sealed record MindMapEdge(
		MindMapNode Child, double X1, double Y1, double X2, double Y2,
		MindMapEdgeKind Kind = MindMapEdgeKind.Curve, double[]? Points = null);

	/// <summary>
	/// The result of <see cref="MindMapLayout.Arrange"/>. <see cref="Nodes"/> has one entry per
	/// visible node, in the order of <see cref="MindMapTree.Visible"/>.
	/// </summary>
	public sealed record MindMapLayoutResult(
		IReadOnlyList<MindMapNodeLayout> Nodes, IReadOnlyList<MindMapEdge> Edges, double Width, double Height, int LeafCount);

	/// <summary>
	/// Places the visible nodes of a tree in the shape of a structure and joins the cards by its rule.
	/// </summary>
	public static class MindMapLayout
	{
		private const double MinNodeWidth = 40;

		// The room between the cards of the structures that are not the mind map
		private const double SiblingGap = 16;
		private const double TreeIndent = 28;
		private const double TreeGuideInset = 12;
		private const double BraceInset = 8;
		private const double BraceTipGap = 6;
		private const double BoneGap = 32;
		private const double RibGap = 24;
		private const double RibIndent = 20;

		// A bone leaves the spine at 60 degrees: it runs half as far as it rises
		private static readonly double BoneRun = 1 / Math.Tan(Math.PI / 3);

		/// <summary>
		/// Lays the tree out as a mind map in one zoom step. <paramref name="naturalWidth"/> measures a
		/// node by its text; the width ends up between the column limits of the step. With
		/// <paramref name="rootAtTop"/> the root takes the row of its first child instead of the
		/// middle between its children. The tree must not change while the call runs, and it is
		/// read on the thread that owns it.
		/// </summary>
		public static MindMapLayoutResult Arrange(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, bool rootAtTop)
			=> Arrange(tree, naturalWidth, zoom, MindMapStructure.MindMap, rootAtTop);

		/// <summary>
		/// Lays the tree out in the given structure. <paramref name="rootAtTop"/> belongs to the mind
		/// map alone; the other structures place their root by their own rule.
		/// </summary>
		public static MindMapLayoutResult Arrange(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, MindMapStructure structure, bool rootAtTop)
			=> Arrange(tree, naturalWidth, zoom, structure, rootAtTop, null);

		/// <summary>
		/// Lays the tree out in the given structure, with cards of a size of their own where a
		/// structure draws its text upright: <paramref name="uprightCardSize"/> gives the width and the
		/// height of such a card, and the organization chart uses it for every node. Without it the
		/// organization chart draws its cards the way the other structures do.
		/// </summary>
		public static MindMapLayoutResult Arrange(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, MindMapStructure structure, bool rootAtTop,
			Func<MindMapNode, (double Width, double Height)>? uprightCardSize)
			=> Arrange(tree, naturalWidth, zoom, structure, rootAtTop, uprightCardSize, null);

		/// <summary>
		/// Lays the tree out in the given structure, using <paramref name="nodeHeight"/> for the cards
		/// of the structures that lay out rows. The organization chart and fishbone keep their own sizes.
	/// Only the mind map reads <paramref name="growth"/> and <paramref name="leftBranches"/>: it grows
	/// to the right, to the left, or both ways, and it takes <paramref name="leftBranches"/> as the
	/// sides of the branches of the root when it grows both ways.
		/// </summary>
		public static MindMapLayoutResult Arrange(
			MindMapTree tree,
			Func<MindMapNode, double> naturalWidth,
			MindMapZoomMetrics zoom,
			MindMapStructure structure,
			bool rootAtTop,
			Func<MindMapNode, (double Width, double Height)>? uprightCardSize,
			Func<MindMapNode, double>? nodeHeight = null,
			MindMapGrowthDirection growth = MindMapGrowthDirection.Right,
			IReadOnlyList<bool>? leftBranches = null)
			=> structure switch
			{
				MindMapStructure.OrgChart => ArrangeOrgChart(tree, naturalWidth, zoom, uprightCardSize),
				MindMapStructure.Tree => ArrangeTree(tree, naturalWidth, zoom, nodeHeight),
				MindMapStructure.Fishbone => ArrangeFishbone(tree, naturalWidth, zoom),
				MindMapStructure.Bracket => ArrangeBracket(tree, naturalWidth, zoom, nodeHeight),
				_ => ArrangeMindMap(tree, naturalWidth, zoom, rootAtTop, nodeHeight, growth, leftBranches),
			};

		// The width of every visible node and the children it shows
		private static (double[] Widths, IReadOnlyList<MindMapNode>[] Children, int LeafCount) Measure(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom)
		{
			var measured = Measure(tree, naturalWidth, zoom, null);
			return (measured.Widths, measured.Children, measured.LeafCount);
		}

		// The size of every visible node and the children it shows
		private static (double[] Widths, double[] Heights, IReadOnlyList<MindMapNode>[] Children, int LeafCount) Measure(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, Func<MindMapNode, double>? nodeHeight)
		{
			var visible = tree.Visible;
			var widths = new double[visible.Count];
			var heights = new double[visible.Count];
			var children = new IReadOnlyList<MindMapNode>[visible.Count];
			var leafCount = 0;

			for (var i = 0; i < visible.Count; i++)
			{
				// Half rounds up, not to even
				var rounded = Math.Round(naturalWidth(visible[i]), MidpointRounding.AwayFromZero);
				widths[i] = Math.Clamp(Math.Max(MinNodeWidth, rounded), zoom.MinColumnWidth, zoom.MaxColumnWidth);
				heights[i] = nodeHeight?.Invoke(visible[i]) ?? zoom.NodeHeight;
				children[i] = tree.GetShownChildren(visible[i]);

				if (children[i].Count == 0)
					leafCount++;
			}

			return (widths, heights, children, leafCount);
		}

		// The x of the first column of a structure that gives every level a column of its own
		private static double[] Columns(IReadOnlyList<MindMapNode> visible, double[] widths, MindMapZoomMetrics zoom)
		{
			// The widest node of a level sets the width of its column
			var columnMax = new double[visible.Max(n => n.Level) + 1];
			for (var i = 0; i < visible.Count; i++)
				columnMax[visible[i].Level] = Math.Max(columnMax[visible[i].Level], widths[i]);

			// A column starts after the widest node of the level before it
			var columnX = new double[columnMax.Length];
			columnX[1] = zoom.Padding;
			for (var level = 2; level < columnX.Length; level++)
				columnX[level] = columnX[level - 1] + columnMax[level - 1] + zoom.ColumnGap;

			return columnX;
		}

		// The middle of every node of a structure that gives every leaf a row of its own: pre-order
		// takes the rows, and a parent takes the middle between its first and last shown child. Only the
		// nodes that include takes join in, as one side of a mind map that grows both ways does
		private static double[] Rows(
			IReadOnlyList<MindMapNode> visible, IReadOnlyList<MindMapNode>[] children, MindMapZoomMetrics zoom, double rowHeight,
			Func<int, bool>? include = null)
		{
			var centerY = new double[visible.Count];
			var leafCount = 0;

			for (var i = 0; i < visible.Count; i++)
			{
				if (children[i].Count == 0 && (include is null || include(i)))
					centerY[i] = zoom.Padding + leafCount++ * rowHeight + rowHeight / 2;
			}

			// Reverse pre-order, so children are placed before their parents
			for (var i = visible.Count - 1; i >= 0; i--)
			{
				var group = children[i];
				if (group.Count > 0 && (include is null || include(i)))
					centerY[i] = (centerY[group[0].Index] + centerY[group[^1].Index]) / 2;
			}

			return centerY;
		}

		private static MindMapNodeLayout Place(MindMapNode node, double x, double centerY, double width, MindMapZoomMetrics zoom)
			=> Place(node, x, centerY, width, zoom.NodeHeight);

		private static MindMapNodeLayout Place(MindMapNode node, double x, double centerY, double width, double height)
		{
			x = Math.Round(x, MidpointRounding.AwayFromZero);
			var y = Math.Round(centerY - height / 2, MidpointRounding.AwayFromZero);

			return new MindMapNodeLayout(node, node.Parent, x, y, centerY, width, height, x + width / 2);
		}

		private static MindMapLayoutResult ArrangeMindMap(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, bool rootAtTop,
			Func<MindMapNode, double>? nodeHeight, MindMapGrowthDirection growth, IReadOnlyList<bool>? leftBranches)
		{
			var visible = tree.Visible;
			var (widths, heights, children, leafCount) = Measure(tree, naturalWidth, zoom, nodeHeight);
			var rowHeight = heights.Max() + zoom.RowHeight - zoom.NodeHeight;

			// A map that grows both ways lays its branches out around the root as long as one of them is on
			// the left; that layout has no use for rootAtTop
			if (growth == MindMapGrowthDirection.Both && SidesOf(visible, children, leftBranches) is { } onLeft)
				return ArrangeMindMapOnBothSides(visible, widths, heights, children, zoom, rowHeight, onLeft);

			var columnX = Columns(visible, widths, zoom);
			var centerY = Rows(visible, children, zoom, rowHeight);

			if (rootAtTop && children[0].Count > 0)
				centerY[0] = centerY[children[0][0].Index];

			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count - 1);
			var right = 0.0;

			for (var i = 0; i < visible.Count; i++)
			{
				var node = visible[i];
				var x = columnX[node.Level];
				nodes[i] = Place(node, x, centerY[i], widths[i], heights[i]);
				right = Math.Max(right, nodes[i].X + widths[i]);

				// Only a node whose parent is drawn gets an edge; the root has none
				if (node.Parent is { Index: >= 0 } parent)
				{
					var parentLayout = nodes[parent.Index];
					edges.Add(new MindMapEdge(node, parentLayout.X + parentLayout.Width, parentLayout.CenterY, nodes[i].X, nodes[i].CenterY));
				}
			}

			var width = right + zoom.Padding;
			var height = zoom.Padding * 2 + Math.Max(1, leafCount) * rowHeight;

			var layout = new MindMapLayoutResult(nodes, edges, width, height, leafCount);

			return growth == MindMapGrowthDirection.Left ? Mirror(layout) : layout;
		}

		// The whole map flipped left to right: every x is measured from the right, the y stays
		private static MindMapLayoutResult Mirror(MindMapLayoutResult layout)
		{
			var width = layout.Width;
			var nodes = new MindMapNodeLayout[layout.Nodes.Count];
			var edges = new MindMapEdge[layout.Edges.Count];

			for (var i = 0; i < nodes.Length; i++)
			{
				var node = layout.Nodes[i];
				nodes[i] = node with { X = width - node.X - node.Width, CenterX = width - node.CenterX };
			}

			for (var i = 0; i < edges.Length; i++)
			{
				var edge = layout.Edges[i];

				// A polyline holds x and y in turn; a brace the x of its line, the y of its top and
				// bottom, and the x of its tip
				double[]? points = null;
				if (edge.Points is { } source)
				{
					points = (double[])source.Clone();
					var step = edge.Kind == MindMapEdgeKind.Brace ? 3 : 2;
					for (var p = 0; p < points.Length; p += step)
						points[p] = width - points[p];
				}

				edges[i] = edge with { X1 = width - edge.X1, X2 = width - edge.X2, Points = points };
			}

			return new MindMapLayoutResult(nodes, edges, width, layout.Height, layout.LeafCount);
		}

		// The side of every visible node of a mind map that grows both ways, the root aside: true for the
		// left. Null without sides that fit the branches of the root one to one and put one of them on
		// the left; the map is laid out the way one that grows to the right is then.
		private static bool[]? SidesOf(
			IReadOnlyList<MindMapNode> visible, IReadOnlyList<MindMapNode>[] children, IReadOnlyList<bool>? leftBranches)
		{
			if (leftBranches is null || leftBranches.Count != children[0].Count || !leftBranches.Any(left => left))
				return null;

			var onLeft = new bool[visible.Count];

			// The nodes are in pre-order, so a branch of the root comes before everything below it
			var branch = 0;
			for (var i = 1; i < visible.Count; i++)
			{
				var node = visible[i];
				onLeft[i] = node.Level == 2 ? leftBranches[branch++] : node.Parent is { } parent && onLeft[parent.Index];
			}

			return onLeft;
		}

		// The root between the two sides: each side holds the branches that belong to it alone and is
		// centered on the root, which lies in the middle between the rows of the taller side
		private static MindMapLayoutResult ArrangeMindMapOnBothSides(
			IReadOnlyList<MindMapNode> visible, double[] widths, double[] heights, IReadOnlyList<MindMapNode>[] children,
			MindMapZoomMetrics zoom, double rowHeight, bool[] onLeft)
		{
			var levels = visible.Max(n => n.Level);

			// How far the column of every level lies from the edge of the root, how wide the side is, the
			// center of its nodes and how many leaves it has
			(double[] Distance, double Width, double[] CenterY, int Leaves) MeasureSide(bool onTheLeft)
			{
				bool Includes(int index) => index > 0 && onLeft[index] == onTheLeft;

				// The widest node of a level sets the width of its column
				var columnMax = new double[levels + 1];
				var leaves = 0;

				for (var i = 1; i < visible.Count; i++)
				{
					if (!Includes(i))
						continue;

					columnMax[visible[i].Level] = Math.Max(columnMax[visible[i].Level], widths[i]);
					if (children[i].Count == 0)
						leaves++;
				}

				// A column lies a gap behind the widest node of the level before it; the side reaches as far
				// as the end of its farthest column
				var distance = new double[levels + 1];
				var span = 0.0;

				for (var level = 2; level <= levels; level++)
				{
					distance[level] = zoom.ColumnGap + (level > 2 ? distance[level - 1] + columnMax[level - 1] : 0);
					if (columnMax[level] > 0)
						span = Math.Max(span, distance[level] + columnMax[level]);
				}

				return (distance, span, Rows(visible, children, zoom, rowHeight, Includes), leaves);
			}

			var left = MeasureSide(onTheLeft: true);
			var right = MeasureSide(onTheLeft: false);

			// The root lies in the middle between the rows of the side with more leaves, one row at least
			var rows = Math.Max(1, Math.Max(left.Leaves, right.Leaves));
			var rootX = zoom.Padding + left.Width;
			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count - 1);

			nodes[0] = Place(visible[0], rootX, zoom.Padding + rows * rowHeight / 2, widths[0], heights[0]);

			for (var i = 1; i < visible.Count; i++)
			{
				var node = visible[i];
				var side = onLeft[i] ? left : right;

				// A side with fewer leaves than the other starts lower, so that both are centered on the root
				nodes[i] = Place(
					node,
					onLeft[i] ? rootX - side.Distance[node.Level] - widths[i] : rootX + widths[0] + side.Distance[node.Level],
					side.CenterY[i] + (rows - side.Leaves) * rowHeight / 2,
					widths[i], heights[i]);

				// Only a node whose parent is drawn gets an edge, from the edge of the parent that faces its side
				if (node.Parent is { Index: >= 0 } parent)
				{
					var from = nodes[parent.Index];
					var to = nodes[i];
					edges.Add(onLeft[i]
						? new MindMapEdge(node, from.X, from.CenterY, to.X + to.Width, to.CenterY)
						: new MindMapEdge(node, from.X + from.Width, from.CenterY, to.X, to.CenterY));
				}
			}

			var width = zoom.Padding + left.Width + widths[0] + right.Width + zoom.Padding;
			var height = zoom.Padding * 2 + rows * rowHeight;

			return new MindMapLayoutResult(nodes, edges, width, height, left.Leaves + right.Leaves);
		}

		// The cards lie as they do in a mind map; a group of children stands behind a brace of its parent
		private static MindMapLayoutResult ArrangeBracket(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, Func<MindMapNode, double>? nodeHeight)
		{
			var visible = tree.Visible;
			var (widths, heights, children, leafCount) = Measure(tree, naturalWidth, zoom, nodeHeight);
			var rowHeight = heights.Max() + zoom.RowHeight - zoom.NodeHeight;
			var columnX = Columns(visible, widths, zoom);
			var centerY = Rows(visible, children, zoom, rowHeight);

			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count);
			var right = 0.0;

			for (var i = 0; i < visible.Count; i++)
			{
				nodes[i] = Place(visible[i], columnX[visible[i].Level], centerY[i], widths[i], heights[i]);
				right = Math.Max(right, nodes[i].X + widths[i]);
			}

			for (var i = 0; i < visible.Count; i++)
			{
				var group = children[i];
				if (group.Count == 0)
					continue;

				var parent = nodes[i];
				var first = nodes[group[0].Index];
				var last = nodes[group[^1].Index];

				// The brace stands right at the children and reaches from the top of everything below the
				// parent to the bottom of it, so that the outermost one spans the whole map
				var braceX = first.X - BraceInset;
				var tipX = parent.X + parent.Width + BraceTipGap;
				var (top, bottom) = ExtentOf(group, children, nodes);

				edges.Add(new MindMapEdge(
					parent.Node, tipX, parent.CenterY, braceX, parent.CenterY,
					MindMapEdgeKind.Brace, [braceX, top, bottom, tipX]));

				// Only the children at both ends are joined to the brace; the others stand at it
				edges.Add(Tick(first));
				if (group.Count > 1)
					edges.Add(Tick(last));
			}

			var width = right + zoom.Padding;
			var height = zoom.Padding * 2 + Math.Max(1, leafCount) * rowHeight;

			return new MindMapLayoutResult(nodes, edges, width, height, leafCount);

			MindMapEdge Tick(MindMapNodeLayout place)
				=> new(
					place.Node,
					place.X - BraceInset,
					place.CenterY,
					place.X,
					place.CenterY,
					MindMapEdgeKind.Polyline,
					[place.X - BraceInset, place.CenterY, place.X, place.CenterY]);
		}

		// The top and the bottom of everything below a group of nodes
		private static (double Top, double Bottom) ExtentOf(
			IReadOnlyList<MindMapNode> group, IReadOnlyList<MindMapNode>[] children, MindMapNodeLayout[] nodes)
		{
			var top = double.MaxValue;
			var bottom = double.MinValue;
			var pending = new Stack<MindMapNode>();

			foreach (var child in group)
				pending.Push(child);

			while (pending.Count > 0)
			{
				var node = pending.Pop();
				var center = nodes[node.Index].CenterY;
				top = Math.Min(top, center);
				bottom = Math.Max(bottom, center);

				foreach (var child in children[node.Index])
					pending.Push(child);
			}

			return (top, bottom);
		}

		// The root at the top: a node takes a row of its level and stands in the middle of its children.
		// With a card size of its own the node writes its name upright, and a row is as tall as its
		// tallest card.
		private static MindMapLayoutResult ArrangeOrgChart(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom,
			Func<MindMapNode, (double Width, double Height)>? uprightCardSize)
		{
			var visible = tree.Visible;
			var children = new IReadOnlyList<MindMapNode>[visible.Count];
			var widths = new double[visible.Count];
			var heights = new double[visible.Count];
			var leafCount = 0;

			for (var i = 0; i < visible.Count; i++)
			{
				children[i] = tree.GetShownChildren(visible[i]);
				if (children[i].Count == 0)
					leafCount++;

				if (uprightCardSize is { } cardSize)
				{
					var card = cardSize(visible[i]);
					widths[i] = card.Width;
					heights[i] = card.Height;
				}
				else
				{
					// Half rounds up, not to even
					var rounded = Math.Round(naturalWidth(visible[i]), MidpointRounding.AwayFromZero);
					widths[i] = Math.Clamp(Math.Max(MinNodeWidth, rounded), zoom.MinColumnWidth, zoom.MaxColumnWidth);
					heights[i] = zoom.NodeHeight;
				}
			}

			// The width a node and everything below it takes: its own card or the row of its children
			var spans = new double[visible.Count];
			var lefts = new double[visible.Count];

			double RowWidth(int index)
			{
				var group = children[index];
				var row = 0.0;

				for (var c = 0; c < group.Count; c++)
					row += spans[group[c].Index] + (c > 0 ? SiblingGap : 0);

				return row;
			}

			for (var i = visible.Count - 1; i >= 0; i--)
				spans[i] = Math.Max(widths[i], RowWidth(i));

			void PlaceSubtree(int index, double left)
			{
				var row = RowWidth(index);
				lefts[index] = left + (spans[index] - widths[index]) / 2;

				var cursor = left + (spans[index] - row) / 2;
				foreach (var child in children[index])
				{
					PlaceSubtree(child.Index, cursor);
					cursor += spans[child.Index] + SiblingGap;
				}
			}

			PlaceSubtree(0, zoom.Padding);

			// A level is as tall as its tallest card, and the next one starts below it
			var levels = visible.Max(n => n.Level);
			var levelHeight = new double[levels + 1];
			var levelY = new double[levels + 1];

			for (var i = 0; i < visible.Count; i++)
				levelHeight[visible[i].Level] = Math.Max(levelHeight[visible[i].Level], heights[i]);

			levelY[1] = zoom.Padding;
			for (var level = 2; level <= levels; level++)
				levelY[level] = levelY[level - 1] + levelHeight[level - 1] + zoom.ColumnGap;

			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count);

			for (var i = 0; i < visible.Count; i++)
			{
				var node = visible[i];
				var x = Math.Round(lefts[i], MidpointRounding.AwayFromZero);
				var y = levelY[node.Level];
				nodes[i] = new MindMapNodeLayout(node, node.Parent, x, y, y + heights[i] / 2, widths[i], heights[i], x + widths[i] / 2);
			}

			for (var i = 0; i < visible.Count; i++)
			{
				var group = children[i];
				if (group.Count == 0)
					continue;

				var parent = nodes[i];
				var parentBottom = parent.Y + parent.Height;
				var busY = parentBottom + zoom.ColumnGap / 2;
				var first = nodes[group[0].Index];
				var last = nodes[group[^1].Index];

				// The line down from the parent and along the row of its children
				edges.Add(new MindMapEdge(
					parent.Node, parent.CenterX, parentBottom, last.CenterX, busY,
					MindMapEdgeKind.Polyline, [parent.CenterX, parentBottom, parent.CenterX, busY, first.CenterX, busY, last.CenterX, busY]));

				foreach (var child in group)
				{
					var place = nodes[child.Index];
					edges.Add(new MindMapEdge(
						child, place.CenterX, busY, place.CenterX, place.Y,
						MindMapEdgeKind.Polyline, [place.CenterX, busY, place.CenterX, place.Y]));
				}
			}

			var width = zoom.Padding * 2 + spans[0];
			var height = levelY[levels] + levelHeight[levels] + zoom.Padding;

			return new MindMapLayoutResult(nodes, edges, width, height, leafCount);
		}

		// One node per row, every level indented: the guide of a parent runs down its children
		private static MindMapLayoutResult ArrangeTree(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, Func<MindMapNode, double>? nodeHeight)
		{
			var visible = tree.Visible;
			var (widths, heights, children, leafCount) = Measure(tree, naturalWidth, zoom, nodeHeight);
			var rowHeight = heights.Max() + zoom.RowHeight - zoom.NodeHeight;

			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count);
			var right = 0.0;

			// The visible nodes are in pre-order, so a node's index is the row it takes
			for (var i = 0; i < visible.Count; i++)
			{
				var node = visible[i];
				var centerY = zoom.Padding + i * rowHeight + rowHeight / 2;
				nodes[i] = Place(node, zoom.Padding + (node.Level - 1) * TreeIndent, centerY, widths[i], heights[i]);
				right = Math.Max(right, nodes[i].X + widths[i]);
			}

			for (var i = 0; i < visible.Count; i++)
			{
				var group = children[i];
				if (group.Count == 0)
					continue;

				var parent = nodes[i];
				var guideX = parent.X + TreeGuideInset;
				var bottom = parent.Y + parent.Height;
				var last = nodes[group[^1].Index];

				edges.Add(new MindMapEdge(
					parent.Node, guideX, bottom, guideX, last.CenterY,
					MindMapEdgeKind.Polyline, [guideX, bottom, guideX, last.CenterY]));

				foreach (var child in group)
				{
					var place = nodes[child.Index];
					edges.Add(new MindMapEdge(
						child, guideX, place.CenterY, place.X, place.CenterY,
						MindMapEdgeKind.Polyline, [guideX, place.CenterY, place.X, place.CenterY]));
				}
			}

			var width = right + zoom.Padding;
			var height = zoom.Padding * 2 + visible.Count * rowHeight;

			return new MindMapLayoutResult(nodes, edges, width, height, leafCount);
		}

		// The root at the right of a spine: the branches of the root are bones above and below it, and
		// everything below a branch is a rib of that bone, one rib per row
		private static MindMapLayoutResult ArrangeFishbone(
			MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom)
		{
			var visible = tree.Visible;
			var (widths, children, leafCount) = Measure(tree, naturalWidth, zoom);
			var branches = children[0];

			// The ribs of every branch, in the order they are drawn
			var ribs = new List<MindMapNode>[branches.Count];
			for (var b = 0; b < branches.Count; b++)
			{
				var list = new List<MindMapNode>();
				CollectRibs(branches[b].Index, children, list);
				ribs[b] = list;
			}

			// How far a branch reaches above or below the spine, and how far left of its bone it lies
			var reach = new double[branches.Count];
			var extent = new double[branches.Count];
			var up = 0.0;
			var down = 0.0;

			for (var b = 0; b < branches.Count; b++)
			{
				var group = ribs[b];
				var tip = (group.Count + 1) * zoom.RowHeight;
				var left = tip * BoneRun + widths[branches[b].Index];

				for (var r = 0; r < group.Count; r++)
					left = Math.Max(left, (r + 1) * zoom.RowHeight * BoneRun + RibGap + (group[r].Level - 3) * RibIndent + widths[group[r].Index]);

				reach[b] = tip + zoom.NodeHeight / 2;
				extent[b] = left;

				if (b % 2 == 0)
					up = Math.Max(up, reach[b]);
				else
					down = Math.Max(down, reach[b]);
			}

			var spineLeft = zoom.Padding;

			// The spine runs through the middle of the root's card, which is all there is without a branch
			var spineY = zoom.Padding + Math.Max(up, zoom.NodeHeight / 2);
			var total = 0.0;
			for (var b = 0; b < branches.Count; b++)
				total += extent[b] + BoneGap;

			var rootX = spineLeft + total;
			var nodes = new MindMapNodeLayout[visible.Count];
			var edges = new List<MindMapEdge>(visible.Count);

			nodes[0] = Place(visible[0], rootX, spineY, widths[0], zoom);

			if (branches.Count > 0)
				edges.Add(new MindMapEdge(
					visible[0], spineLeft, spineY, rootX, spineY,
					MindMapEdgeKind.Polyline, [spineLeft, spineY, rootX, spineY]));

			var cursor = rootX;

			for (var b = 0; b < branches.Count; b++)
			{
				var branch = branches[b];
				var group = ribs[b];
				var side = b % 2 == 0 ? -1 : 1;
				var tip = (group.Count + 1) * zoom.RowHeight;

				// The branch itself stands at the end of its bone
				var tipX = cursor - tip * BoneRun;
				var tipY = spineY + side * tip;
				nodes[branch.Index] = Place(branch, tipX - widths[branch.Index], tipY, widths[branch.Index], zoom);

				edges.Add(new MindMapEdge(
					branch, cursor, spineY, tipX, tipY,
					MindMapEdgeKind.Polyline, [cursor, spineY, tipX, tipY]));

				for (var r = 0; r < group.Count; r++)
				{
					var rib = group[r];
					var attachX = cursor - (r + 1) * zoom.RowHeight * BoneRun;
					var attachY = spineY + side * (r + 1) * zoom.RowHeight;
					var ribX = attachX - RibGap - (rib.Level - 3) * RibIndent - widths[rib.Index];

					nodes[rib.Index] = Place(rib, ribX, attachY, widths[rib.Index], zoom);

					edges.Add(new MindMapEdge(
						rib, attachX, attachY, nodes[rib.Index].X + widths[rib.Index], attachY,
						MindMapEdgeKind.Polyline, [attachX, attachY, nodes[rib.Index].X + widths[rib.Index], attachY]));
				}

				cursor -= extent[b] + BoneGap;
			}

			var width = nodes[0].X + widths[0] + zoom.Padding;

			// The root alone takes no bone, and its card is the tallest thing there is
			var height = spineY + Math.Max(down, zoom.NodeHeight / 2) + zoom.Padding;

			return new MindMapLayoutResult(nodes, edges, width, height, leafCount);
		}

		// Every node below a branch, in the order the map draws them
		private static void CollectRibs(int index, IReadOnlyList<MindMapNode>[] children, List<MindMapNode> into)
		{
			foreach (var child in children[index])
			{
				into.Add(child);
				CollectRibs(child.Index, children, into);
			}
		}
	}
}
