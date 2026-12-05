// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapLayoutTests
	{
		private static ListedItem Folder(string path, FileAttributes attributes = FileAttributes.Directory) => new(null)
		{
			ItemPath = path,
			ItemNameRaw = Path.GetFileName(path),
			PrimaryItemAttribute = StorageItemTypes.Folder,
			ItemType = "Folder",
			ItemFileAttributes = attributes,
		};

		private static ListedItem File(string path) => new(null)
		{
			ItemPath = path,
			ItemNameRaw = Path.GetFileName(path),
			PrimaryItemAttribute = StorageItemTypes.File,
			ItemType = "File",
		};

		// Root → A (folder), b (file); A → a1, a2
		private static MindMapTree ThreeLevelTree()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2")]);
			tree.ExpandLoadedFolders(2);
			return tree;
		}

		private static MindMapZoomMetrics Zoom100 => MindMapZoomMetrics.Get(MindMapZoomLevel.Normal100);

		[TestMethod]
		[DataRow(MindMapZoomLevel.Compact75, 75, 24, 22, 12, 14, 44, 16, 55, 206)]
		[DataRow(MindMapZoomLevel.Small90, 90, 28, 25, 13, 15, 50, 20, 59, 223)]
		[DataRow(MindMapZoomLevel.Normal100, 100, 32, 28, 14, 16, 56, 24, 64, 240)]
		[DataRow(MindMapZoomLevel.Large115, 115, 36, 31, 15, 17, 62, 28, 69, 257)]
		[DataRow(MindMapZoomLevel.Relaxed130, 130, 40, 34, 16, 18, 68, 32, 73, 274)]
		public void Get_ReturnsTheFiveSpecifiedSteps(MindMapZoomLevel level, int pct, double row, double nodeH, double font, double icon, double gap, double pad, double minCol, double maxCol)
		{
			var z = MindMapZoomMetrics.Get(level);
			Assert.AreEqual(pct, z.Percent);
			Assert.AreEqual(row, z.RowHeight);
			Assert.AreEqual(nodeH, z.NodeHeight);
			Assert.AreEqual(font, z.FontSize);
			Assert.AreEqual(icon, z.IconSize);
			Assert.AreEqual(gap, z.ColumnGap);
			Assert.AreEqual(pad, z.Padding);
			Assert.AreEqual(minCol, z.MinColumnWidth);
			Assert.AreEqual(maxCol, z.MaxColumnWidth);
		}

		// Visible order: Root, A, a1, a2, b. The leaves a1, a2 and b take rows 0, 1 and 2
		[TestMethod]
		public void Arrange_LeavesTakeConsecutiveRows_AndParentCentersOnChildren()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: false);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(24, nodes["Root"].X);
			Assert.AreEqual(180, nodes["A"].X);
			Assert.AreEqual(180, nodes["b"].X);
			Assert.AreEqual(336, nodes["a1"].X);
			Assert.AreEqual(26, nodes["a1"].Y);
			Assert.AreEqual(58, nodes["a2"].Y);
			Assert.AreEqual(90, nodes["b"].Y);
			Assert.AreEqual(42, nodes["A"].Y);      // Centered on a1 (middle 40) and a2 (middle 72)
			Assert.AreEqual(66, nodes["Root"].Y);   // Centered on A (middle 56) and b (middle 104)
			Assert.AreEqual(100, nodes["A"].Width);
			Assert.AreEqual(28, nodes["A"].Height);
			Assert.AreEqual(460, result.Width);     // 336 + 100 + 24
			Assert.AreEqual(144, result.Height);    // 24 × 2 + 3 × 32
			Assert.AreEqual(3, result.LeafCount);
		}

		[TestMethod]
		public void Arrange_RootAtTop_PutsRootOnFirstChildRow()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: true);
			Assert.AreEqual(result.Nodes[1].Y, result.Nodes[0].Y);
			Assert.AreEqual(result.Nodes[1].CenterY, result.Nodes[0].CenterY);
		}

		[TestMethod]
		public void Arrange_IsTheSameForATreeThatDidNotChange()
		{
			// The panel keeps the connector of a row while two layouts in a row are equal. That only
			// spares the row a new geometry if a tree that did not change always lays out the same
			var tree = ThreeLevelTree();
			var first = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop: true);
			var second = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop: true);
			Assert.IsTrue(first.Nodes.SequenceEqual(second.Nodes));

			tree.Toggle(tree.Root.Children![0]);
			var third = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop: true);
			Assert.IsFalse(second.Nodes.SequenceEqual(third.Nodes));
		}

		[TestMethod]
		public void Arrange_ClampsNodeWidths_AndNextColumnStartsAfterTheWidestNode()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), n => n.Name == "A" ? 1000 : 10, Zoom100, rootAtTop: true);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);
			Assert.AreEqual(240, nodes["A"].Width);   // MaxColumnWidth
			Assert.AreEqual(64, nodes["b"].Width);    // MinColumnWidth
			Assert.AreEqual(440, nodes["a1"].X);      // 144 + 240 + 56: column 2 = 24 + 64 + 56 (the root is clamped to 64), column 3 starts after the widest node of its level (A)
			Assert.AreEqual(64, nodes["a1"].Width);   // 10 is clamped up to 64
		}

		[TestMethod]
		public void Arrange_EdgesGoFromParentRightEdgeToChildLeftEdge()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: true);
			Assert.AreEqual(4, result.Edges.Count);   // The visible nodes without the root
			var edge = result.Edges.Single(e => e.Child.Name == "a1");
			var a = result.Nodes.Single(n => n.Node.Name == "A");
			Assert.AreEqual(a.X + a.Width, edge.X1);
			Assert.AreEqual(a.CenterY, edge.Y1);
			Assert.AreEqual(result.Nodes.Single(n => n.Node.Name == "a1").X, edge.X2);
			Assert.AreEqual(result.Nodes.Single(n => n.Node.Name == "a1").CenterY, edge.Y2);
		}

		[TestMethod]
		public void Arrange_HeightCountsOnlyLeaves_WithAtLeastOneRow()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var result = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop: true);
			Assert.AreEqual(80, result.Height);      // 24 × 2 + 1 × 32
			Assert.AreEqual(148, result.Width);      // 24 + 100 + 24
			Assert.AreEqual(1, result.LeafCount);
			Assert.IsEmpty(result.Edges);
		}
	}
}
