// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.Text;
using WinRT;

namespace Files.App.Views.Layouts
{
	/// <summary>
	/// The items panel of the mind map. Child <c>i</c> is the row of <see cref="MindMapTree.Visible"/>[i]:
	/// the panel measures the rows, asks <see cref="MindMapLayout"/> where they go and places them there.
	/// It hands a row its connector through <see cref="ConnectorProperty"/>; the page sets the other
	/// attached properties, which the node template binds to.
	/// </summary>
	public sealed partial class MindMapPanel : Panel
	{
		public static readonly DependencyProperty TreeProperty = DependencyProperty.Register(
			nameof(Tree),
			typeof(MindMapTree),
			typeof(MindMapPanel),
			new PropertyMetadata(null, OnLayoutInputChanged));

		/// <summary>
		/// The tree whose visible nodes the children show.
		/// </summary>
		public MindMapTree? Tree
		{
			get => (MindMapTree?)GetValue(TreeProperty);
			set => SetValue(TreeProperty, value);
		}

		public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
			nameof(Zoom),
			typeof(MindMapZoomMetrics),
			typeof(MindMapPanel),
			new PropertyMetadata(null, OnLayoutInputChanged));

		/// <summary>
		/// The sizes of the current zoom step.
		/// </summary>
		public MindMapZoomMetrics? Zoom
		{
			get => (MindMapZoomMetrics?)GetValue(ZoomProperty);
			set => SetValue(ZoomProperty, value);
		}

		public static readonly DependencyProperty RootAtTopProperty = DependencyProperty.Register(
			nameof(RootAtTop),
			typeof(bool),
			typeof(MindMapPanel),
			new PropertyMetadata(true, OnLayoutInputChanged));

		/// <summary>
		/// The root takes the row of its first child instead of the middle between its children.
		/// </summary>
		public bool RootAtTop
		{
			get => (bool)GetValue(RootAtTopProperty);
			set => SetValue(RootAtTopProperty, value);
		}

		/// <summary>
		/// The result of the last layout, or null before the first one.
		/// </summary>
		public MindMapLayoutResult? LayoutResult { get; private set; }

		// The zoom step LayoutResult was laid out with
		private MindMapZoomMetrics? layoutZoom;

		// The connector of each row of LayoutResult, in the order of its nodes. They are the same
		// instances from one measure to the next as long as the layout does not change
		private Geometry?[] layoutConnectors = [];

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		protected override Size MeasureOverride(Size availableSize)
		{
			var tree = Tree;
			var zoom = Zoom;

			if (tree is null || zoom is null)
				return MeasureNaturally(zoom);

			MindMapLayoutResult layout;

			if (ChildrenShowTree(tree))
			{
				// Two passes: the natural widths set the columns, then every row is measured to its column width
				var naturalWidths = new double[Children.Count];
				var naturalSize = new Size(double.PositiveInfinity, zoom.NodeHeight);

				for (var i = 0; i < Children.Count; i++)
				{
					Children[i].Measure(naturalSize);
					naturalWidths[i] = Children[i].DesiredSize.Width;
				}

				layout = MindMapLayout.Arrange(tree, node => naturalWidths[node.Index], zoom, RootAtTop);

				// The connectors stay while the layout is the same. A row that is given a new geometry
				// measures again and with it this panel, so fresh ones on every pass would never let
				// the layout settle
				if (LayoutResult is null || !LayoutResult.Nodes.SequenceEqual(layout.Nodes))
					layoutConnectors = CreateConnectors(layout);

				LayoutResult = layout;
				layoutZoom = zoom;
			}
			else if (LayoutResult is { } previous && previous.Nodes.Count == Children.Count && layoutZoom == zoom)
			{
				// The rows are still those of the previous layout while the tree has moved on, for example
				// while a redraw is pending: that layout stays the right one for them until the list catches up
				layout = previous;
			}
			else
			{
				return MeasureNaturally(zoom);
			}

			for (var i = 0; i < Children.Count; i++)
				Children[i].Measure(new Size(layout.Nodes[i].Width, zoom.NodeHeight));

			return new Size(layout.Width, layout.Height);
		}

		// Whether every row shows the node the tree places at its index
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private bool ChildrenShowTree(MindMapTree tree)
		{
			var visible = tree.Visible;

			if (Children.Count != visible.Count)
				return false;

			for (var i = 0; i < Children.Count; i++)
			{
				if (Children[i] is not ListViewItem { Content: var content } || !ReferenceEquals(content, visible[i].Item))
					return false;
			}

			return true;
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var layout = LayoutResult;
			var connectors = layoutConnectors;

			if (layout is null || connectors.Length != Children.Count || layout.Nodes.Count != Children.Count)
				return finalSize;

			for (var i = 0; i < Children.Count; i++)
			{
				var node = layout.Nodes[i];
				Children[i].Arrange(new Rect(node.X, node.Y, node.Width, node.Height));

				// The root's connector is null, so a reused row never keeps the one before
				SetConnector(Children[i], connectors[i]);
			}

			return new Size(layout.Width, layout.Height);
		}

		private Size MeasureNaturally(MindMapZoomMetrics? zoom)
		{
			var size = new Size(double.PositiveInfinity, zoom?.NodeHeight ?? double.PositiveInfinity);
			var width = 0.0;
			var height = 0.0;

			foreach (var child in Children)
			{
				child.Measure(size);
				width = Math.Max(width, child.DesiredSize.Width);
				height += child.DesiredSize.Height;
			}

			return new Size(width, height);
		}

		// The connector of every row of a layout, in the order of its nodes; the root's is null.
		// The positions come from the layout alone: a node's Index is rewritten whenever the tree
		// refreshes, so it cannot locate anything in a layout that was made before that.
		private static Geometry?[] CreateConnectors(MindMapLayoutResult layout)
		{
			var nodes = layout.Nodes;
			var indexes = new Dictionary<MindMapNode, int>(nodes.Count);

			for (var i = 0; i < nodes.Count; i++)
				indexes.Add(nodes[i].Node, i);

			var connectors = new Geometry?[nodes.Count];

			for (var i = 0; i < nodes.Count; i++)
			{
				// Only a node below the root has an edge
				if (nodes[i].Parent is { } parent && indexes.TryGetValue(parent, out var parentIndex))
					connectors[i] = CreateConnector(nodes[parentIndex], nodes[i]);
			}

			return connectors;
		}

		// The edge from the right edge of the parent to the left edge of the node, relative to the node
		private static Geometry CreateConnector(MindMapNodeLayout parent, MindMapNodeLayout node)
		{
			var start = new Point(parent.X + parent.Width - node.X, parent.CenterY - node.Y);
			var end = new Point(0, node.Height / 2);
			var middleX = (start.X + end.X) / 2;

			var segment = new BezierSegment
			{
				Point1 = new Point(middleX, start.Y),
				Point2 = new Point(middleX, end.Y),
				Point3 = end,
			};

			var figure = new PathFigure { StartPoint = start, Segments = [segment] };

			return new PathGeometry { Figures = [figure] };
		}

		private static void OnLayoutInputChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
			=> ((MindMapPanel)sender).InvalidateMeasure();

		public static readonly DependencyProperty ConnectorProperty = DependencyProperty.RegisterAttached(
			"Connector",
			typeof(Geometry),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		[DynamicWindowsRuntimeCast(typeof(Geometry))]
		public static Geometry? GetConnector(DependencyObject obj) => (Geometry?)obj.GetValue(ConnectorProperty);

		public static void SetConnector(DependencyObject obj, Geometry? value) => obj.SetValue(ConnectorProperty, value);

		public static readonly DependencyProperty ConnectorBrushProperty = DependencyProperty.RegisterAttached(
			"ConnectorBrush",
			typeof(Brush),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		public static Brush? GetConnectorBrush(DependencyObject obj) => (Brush?)obj.GetValue(ConnectorBrushProperty);

		public static void SetConnectorBrush(DependencyObject obj, Brush? value) => obj.SetValue(ConnectorBrushProperty, value);

		public static readonly DependencyProperty NodeBackgroundProperty = DependencyProperty.RegisterAttached(
			"NodeBackground",
			typeof(Brush),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		public static Brush? GetNodeBackground(DependencyObject obj) => (Brush?)obj.GetValue(NodeBackgroundProperty);

		public static void SetNodeBackground(DependencyObject obj, Brush? value) => obj.SetValue(NodeBackgroundProperty, value);

		public static readonly DependencyProperty NodeBorderBrushProperty = DependencyProperty.RegisterAttached(
			"NodeBorderBrush",
			typeof(Brush),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		public static Brush? GetNodeBorderBrush(DependencyObject obj) => (Brush?)obj.GetValue(NodeBorderBrushProperty);

		public static void SetNodeBorderBrush(DependencyObject obj, Brush? value) => obj.SetValue(NodeBorderBrushProperty, value);

		public static readonly DependencyProperty NodeForegroundProperty = DependencyProperty.RegisterAttached(
			"NodeForeground",
			typeof(Brush),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		public static Brush? GetNodeForeground(DependencyObject obj) => (Brush?)obj.GetValue(NodeForegroundProperty);

		public static void SetNodeForeground(DependencyObject obj, Brush? value) => obj.SetValue(NodeForegroundProperty, value);

		public static readonly DependencyProperty NameFontWeightProperty = DependencyProperty.RegisterAttached(
			"NameFontWeight",
			typeof(FontWeight),
			typeof(MindMapPanel),
			new PropertyMetadata(FontWeights.Normal));

		public static FontWeight GetNameFontWeight(DependencyObject obj) => (FontWeight)obj.GetValue(NameFontWeightProperty);

		public static void SetNameFontWeight(DependencyObject obj, FontWeight value) => obj.SetValue(NameFontWeightProperty, value);

		public static readonly DependencyProperty NameFontSizeProperty = DependencyProperty.RegisterAttached(
			"NameFontSize",
			typeof(double),
			typeof(MindMapPanel),
			new PropertyMetadata(14d));

		public static double GetNameFontSize(DependencyObject obj) => (double)obj.GetValue(NameFontSizeProperty);

		public static void SetNameFontSize(DependencyObject obj, double value) => obj.SetValue(NameFontSizeProperty, value);

		public static readonly DependencyProperty IconSizeProperty = DependencyProperty.RegisterAttached(
			"IconSize",
			typeof(double),
			typeof(MindMapPanel),
			new PropertyMetadata(16d));

		public static double GetIconSize(DependencyObject obj) => (double)obj.GetValue(IconSizeProperty);

		public static void SetIconSize(DependencyObject obj, double value) => obj.SetValue(IconSizeProperty, value);

		public static readonly DependencyProperty NodeOpacityProperty = DependencyProperty.RegisterAttached(
			"NodeOpacity",
			typeof(double),
			typeof(MindMapPanel),
			new PropertyMetadata(1d));

		public static double GetNodeOpacity(DependencyObject obj) => (double)obj.GetValue(NodeOpacityProperty);

		public static void SetNodeOpacity(DependencyObject obj, double value) => obj.SetValue(NodeOpacityProperty, value);

		public static readonly DependencyProperty HandleVisibilityProperty = DependencyProperty.RegisterAttached(
			"HandleVisibility",
			typeof(Visibility),
			typeof(MindMapPanel),
			new PropertyMetadata(Visibility.Collapsed));

		public static Visibility GetHandleVisibility(DependencyObject obj) => (Visibility)obj.GetValue(HandleVisibilityProperty);

		public static void SetHandleVisibility(DependencyObject obj, Visibility value) => obj.SetValue(HandleVisibilityProperty, value);

		public static readonly DependencyProperty IsHandleBusyProperty = DependencyProperty.RegisterAttached(
			"IsHandleBusy",
			typeof(bool),
			typeof(MindMapPanel),
			new PropertyMetadata(false));

		public static bool GetIsHandleBusy(DependencyObject obj) => (bool)obj.GetValue(IsHandleBusyProperty);

		public static void SetIsHandleBusy(DependencyObject obj, bool value) => obj.SetValue(IsHandleBusyProperty, value);

		public static readonly DependencyProperty IsHandleOpenProperty = DependencyProperty.RegisterAttached(
			"IsHandleOpen",
			typeof(bool),
			typeof(MindMapPanel),
			new PropertyMetadata(false));

		public static bool GetIsHandleOpen(DependencyObject obj) => (bool)obj.GetValue(IsHandleOpenProperty);

		public static void SetIsHandleOpen(DependencyObject obj, bool value) => obj.SetValue(IsHandleOpenProperty, value);

		public static readonly DependencyProperty HandleToolTipProperty = DependencyProperty.RegisterAttached(
			"HandleToolTip",
			typeof(string),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		public static string? GetHandleToolTip(DependencyObject obj) => (string?)obj.GetValue(HandleToolTipProperty);

		public static void SetHandleToolTip(DependencyObject obj, string? value) => obj.SetValue(HandleToolTipProperty, value);

		public static readonly DependencyProperty ChipTextProperty = DependencyProperty.RegisterAttached(
			"ChipText",
			typeof(string),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		public static string? GetChipText(DependencyObject obj) => (string?)obj.GetValue(ChipTextProperty);

		public static void SetChipText(DependencyObject obj, string? value) => obj.SetValue(ChipTextProperty, value);

		public static readonly DependencyProperty ChipToolTipProperty = DependencyProperty.RegisterAttached(
			"ChipToolTip",
			typeof(string),
			typeof(MindMapPanel),
			new PropertyMetadata(null));

		public static string? GetChipToolTip(DependencyObject obj) => (string?)obj.GetValue(ChipToolTipProperty);

		public static void SetChipToolTip(DependencyObject obj, string? value) => obj.SetValue(ChipToolTipProperty, value);
	}
}
