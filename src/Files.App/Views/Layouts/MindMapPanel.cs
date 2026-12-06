// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Microsoft.UI.Xaml;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinRT;

namespace Files.App.Views.Layouts
{
	/// <summary>
	/// The items panel of the mind map. Child <c>i</c> is the row of <see cref="MindMapTree.Visible"/>[i]:
	/// the panel measures the rows, asks <see cref="MindMapLayout"/> where they go and places them there.
	/// The page draws the edges of <see cref="LayoutResult"/> behind the rows.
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

		/// <summary>
		/// Raised when the rows were laid out differently than before. The page draws the edges of the
		/// layout; this panel only places the rows.
		/// </summary>
		public event EventHandler? LayoutChanged;

		/// <summary>
		/// Raised for a row whose item changed since the panel last saw it. A list with a custom items
		/// panel raises no ContainerContentChanging, so this is what tells the page which row shows which item.
		/// </summary>
		public event EventHandler<MindMapRowEventArgs>? RowPaired;

		// The zoom step LayoutResult was laid out with
		private MindMapZoomMetrics? layoutZoom;

		// The item each row showed when the panel last saw it
		private readonly ConditionalWeakTable<DependencyObject, SeenItem> seenItems = new();

		// The natural width of a row with what it was measured for: a row is measured again only when
		// one of these differs, which keeps a pass over a large map from measuring every row twice
		private readonly ConditionalWeakTable<DependencyObject, NaturalWidth> naturalWidths = new();

		/// <summary>
		/// Drops the natural width kept for a row, so that the next pass measures it again. The page
		/// calls this for a row whose look changed, which is what the width of a row is made of.
		/// </summary>
		public void InvalidateNaturalWidth(DependencyObject row)
			=> naturalWidths.Remove(row);

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		protected override Size MeasureOverride(Size availableSize)
		{
			PairRows();

			var tree = Tree;
			var zoom = Zoom;

			if (tree is null || zoom is null)
				return MeasureNaturally(zoom);

			MindMapLayoutResult layout;

			if (ChildrenShowTree(tree))
			{
				// Two passes: the natural widths set the columns, then every row is measured to its column width
				var widths = new double[Children.Count];
				var naturalSize = new Size(double.PositiveInfinity, zoom.NodeHeight);
				var visible = tree.Visible;

				for (var i = 0; i < Children.Count; i++)
				{
					var node = visible[i];
					var showChip = node.HiddenFileCount > 0 && !node.IsExpanded;

					// A row that shows the same item with the same look is as wide as it was
					if (naturalWidths.TryGetValue(Children[i], out var kept) &&
						ReferenceEquals(kept.Item, node.Item) &&
						kept.ShowChip == showChip &&
						kept.IsExpandable == node.IsExpandable &&
						kept.FontSize == zoom.FontSize &&
						kept.IconSize == zoom.IconSize)
					{
						widths[i] = kept.Width;
						continue;
					}

					Children[i].Measure(naturalSize);
					widths[i] = Children[i].DesiredSize.Width;

					if (kept is null)
						naturalWidths.Add(Children[i], new NaturalWidth(node.Item, showChip, node.IsExpandable, zoom.FontSize, zoom.IconSize, widths[i]));
					else
						kept.Update(node.Item, showChip, node.IsExpandable, zoom.FontSize, zoom.IconSize, widths[i]);
				}

				layout = MindMapLayout.Arrange(tree, node => widths[node.Index], zoom, RootAtTop);

				// The rows are only told when their places changed: a redraw for every measure would never let the layout settle
				if (LayoutResult is null || !LayoutResult.Nodes.SequenceEqual(layout.Nodes))
					LayoutChanged?.Invoke(this, EventArgs.Empty);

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

		// Tells the page about every row that shows another item than it did before
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private void PairRows()
		{
			foreach (var child in Children)
			{
				if (child is not ListViewItem row)
					continue;

				var item = row.Content;
				var seen = seenItems.GetValue(row, static _ => new SeenItem());

				if (ReferenceEquals(seen.Item, item))
					continue;

				seen.Item = item;
				RowPaired?.Invoke(this, new MindMapRowEventArgs(row, item));
			}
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

			if (layout is null || layout.Nodes.Count != Children.Count)
				return finalSize;

			for (var i = 0; i < Children.Count; i++)
			{
				var node = layout.Nodes[i];
				Children[i].Arrange(new Rect(node.X, node.Y, node.Width, node.Height));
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

		private static void OnLayoutInputChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
			=> ((MindMapPanel)sender).InvalidateMeasure();

		/// <summary>
		/// A row of the panel and the item it shows.
		/// </summary>
		public sealed class MindMapRowEventArgs(ListViewItem container, object? item) : EventArgs
		{
			public ListViewItem Container { get; } = container;
			public object? Item { get; } = item;
		}

		private sealed class SeenItem
		{
			public object? Item { get; set; }
		}

		// What a row's natural width was measured for: the item it shows and the parts of its look
		// that make it wider or narrower
		private sealed class NaturalWidth(object? item, bool showChip, bool isExpandable, double fontSize, double iconSize, double width)
		{
			public object? Item { get; private set; } = item;
			public bool ShowChip { get; private set; } = showChip;
			public bool IsExpandable { get; private set; } = isExpandable;
			public double FontSize { get; private set; } = fontSize;
			public double IconSize { get; private set; } = iconSize;
			public double Width { get; private set; } = width;

			public void Update(object? item, bool showChip, bool isExpandable, double fontSize, double iconSize, double width)
			{
				Item = item;
				ShowChip = showChip;
				IsExpandable = isExpandable;
				FontSize = fontSize;
				IconSize = iconSize;
				Width = width;
			}
		}
	}
}