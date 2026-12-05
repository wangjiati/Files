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

		// Root → A（文件夹）、b（文件）；A → a1、a2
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

		// 可见顺序：Root、A、a1、a2、b。叶子 a1、a2、b 依次占第 0、1、2 行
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
			Assert.AreEqual(42, nodes["A"].Y);      // 居中于 a1（中线 40）和 a2（中线 72）
			Assert.AreEqual(66, nodes["Root"].Y);   // 居中于 A（中线 56）和 b（中线 104）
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
		public void Arrange_ClampsNodeWidths_AndNextColumnStartsAfterTheWidestNode()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), n => n.Name == "A" ? 1000 : 10, Zoom100, rootAtTop: true);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);
			Assert.AreEqual(240, nodes["A"].Width);   // MaxColumnWidth
			Assert.AreEqual(64, nodes["b"].Width);    // MinColumnWidth
			Assert.AreEqual(440, nodes["a1"].X);      // 144 + 240 + 56：第 2 列 = 24 + 64 + 56（根钳到 64），第 3 列排在本层最宽的节点（A）之后
			Assert.AreEqual(64, nodes["a1"].Width);   // 10 向上钳到 64
		}

		[TestMethod]
		public void Arrange_EdgesGoFromParentRightEdgeToChildLeftEdge()
		{
			var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: true);
			Assert.AreEqual(4, result.Edges.Count);   // 可见节点数减根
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
