// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using System;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapStructureTests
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

		// Root → A, b, c (three children); A → a1, a2
		private static MindMapTree ThreeChildrenTree()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b"), File(@"C:\Root\c")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2")]);
			tree.ExpandLoadedFolders(2);
			return tree;
		}

		private static MindMapZoomMetrics Zoom => MindMapZoomMetrics.Natural;

		private static MindMapLayoutResult Arrange(MindMapTree tree, MindMapStructure structure)
			=> MindMapLayout.Arrange(tree, _ => 100, Zoom, structure, rootAtTop: true);

		// The structure the page draws is the one the tree is arranged in
		[TestMethod]
		public void Arrange_UsesTheStructureItIsAskedFor()
		{
			var tree = ThreeLevelTree();

			Assert.AreEqual(4, Arrange(tree, MindMapStructure.MindMap).Edges.Count);      // one curve per node that is not the root
			Assert.AreEqual(6, Arrange(tree, MindMapStructure.OrgChart).Edges.Count);     // a bus per group and a stub per child
			Assert.AreEqual(6, Arrange(tree, MindMapStructure.Tree).Edges.Count);         // a guide per group and a tick per child
			Assert.AreEqual(5, Arrange(tree, MindMapStructure.Fishbone).Edges.Count);     // the spine, a bone per branch, a rib per node below a branch
			Assert.AreEqual(6, Arrange(tree, MindMapStructure.Bracket).Edges.Count);       // a brace per group, and a tick for its first and last child
		}

		// The root at the top: a node takes the row of its level and stands in the middle of its children
		[TestMethod]
		public void Arrange_OrgChart_PutsEveryLevelOnARowBelowItsParent()
		{
			var result = Arrange(ThreeLevelTree(), MindMapStructure.OrgChart);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(24, nodes["Root"].Y);
			Assert.AreEqual(108, nodes["A"].Y);
			Assert.AreEqual(108, nodes["b"].Y);
			Assert.AreEqual(192, nodes["a1"].Y);
			Assert.AreEqual(192, nodes["a2"].Y);

			// A stands in the middle of a1 and a2, which are leaves of the same width
			Assert.AreEqual((nodes["a1"].CenterX + nodes["a2"].CenterX) / 2, nodes["A"].CenterX);

			// The line of a group runs along the row of its children, and every child is reached by a stub
			var bus = result.Edges.Single(e => e.Child.Name == "Root");
			Assert.AreEqual(MindMapEdgeKind.Polyline, bus.Kind);
			Assert.AreEqual(nodes["Root"].CenterX, bus.Points![0]);
			Assert.AreEqual(nodes["A"].CenterX, bus.Points![4]);
			Assert.AreEqual(nodes["b"].CenterX, bus.Points![6]);
			Assert.AreEqual(bus.Points![3], result.Edges.Single(e => e.Child.Name == "A" && e.Points!.Length == 4).Y1);
		}

		// With a card size of its own a node writes its name upright, and a row is as tall as its tallest card
		[TestMethod]
		public void Arrange_OrgChart_WithUprightCards_MakesEveryRowAsTallAsItsTallestCard()
		{
			var tree = ThreeLevelTree();
			var result = MindMapLayout.Arrange(
				tree, _ => 100, Zoom, MindMapStructure.OrgChart, rootAtTop: true,
				node => (52, node.Name.Length * 18));

			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(52, nodes["Root"].Width);
			Assert.AreEqual(4 * 18, nodes["Root"].Height);   // "Root"
			Assert.AreEqual(18, nodes["b"].Height);          // "b"

			// The rows start below the tallest card of the level above them
			Assert.AreEqual(24, nodes["Root"].Y);
			Assert.AreEqual(24 + 4 * 18 + Zoom.ColumnGap, nodes["A"].Y);
			Assert.AreEqual(24 + 4 * 18 + Zoom.ColumnGap + 18 + Zoom.ColumnGap, nodes["a1"].Y);
			Assert.AreEqual(nodes["a1"].Y, nodes["a2"].Y);
		}

		// One node per row, every level indented, and the guide of a parent runs down its children
		[TestMethod]
		public void Arrange_Tree_PutsEveryNodeOnARowOfItsOwnAndIndentsTheLevels()
		{
			var result = Arrange(ThreeLevelTree(), MindMapStructure.Tree);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			// The visible nodes are in pre-order, so a node's place among them is the row it takes
			Assert.AreEqual(26, nodes["Root"].Y);
			Assert.AreEqual(58, nodes["A"].Y);
			Assert.AreEqual(90, nodes["a1"].Y);
			Assert.AreEqual(122, nodes["a2"].Y);
			Assert.AreEqual(154, nodes["b"].Y);

			Assert.AreEqual(24, nodes["Root"].X);
			Assert.AreEqual(52, nodes["A"].X);
			Assert.AreEqual(80, nodes["a1"].X);

			// The guide of the root runs from below it to the middle of its last child
			var guide = result.Edges.Single(e => e.Child.Name == "Root");
			Assert.AreEqual(nodes["Root"].X + 12, guide.Points![0]);
			Assert.AreEqual(nodes["Root"].Y + nodes["Root"].Height, guide.Points![1]);
			Assert.AreEqual(nodes["b"].CenterY, guide.Points![3]);
		}

		// The root at the right of a spine, the branches above and below it, and the bones at 60 degrees
		[TestMethod]
		public void Arrange_Fishbone_PutsTheRootAtTheRightAndLeavesTheSpineAtSixtyDegrees()
		{
			var result = Arrange(ThreeLevelTree(), MindMapStructure.Fishbone);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			// The root stands at the right of everything else, on the spine
			Assert.IsTrue(nodes["Root"].X > nodes["A"].X);
			Assert.IsTrue(nodes["Root"].X > nodes["a1"].X);

			var spine = result.Edges.Single(e => e.Child.Name == "Root");
			Assert.AreEqual(MindMapEdgeKind.Polyline, spine.Kind);
			Assert.AreEqual(spine.Points![1], spine.Points![3]);       // the spine is level
			Assert.AreEqual(nodes["Root"].CenterY, spine.Points![1]);

			// The first branch is above the spine and the second one below it
			Assert.IsTrue(nodes["A"].CenterY < nodes["Root"].CenterY);
			Assert.IsTrue(nodes["b"].CenterY > nodes["Root"].CenterY);

			// A bone runs half as far as it rises: the angle to the spine is 60 degrees
			var bone = result.Edges.Single(e => e.Child.Name == "A");
			var run = Math.Abs(bone.Points![2] - bone.Points![0]);
			var rise = Math.Abs(bone.Points![3] - bone.Points![1]);
			Assert.AreEqual(1 / Math.Tan(Math.PI / 3), run / rise, 1e-9);

			// Everything below a branch is a rib of its bone, one row per node
			var rib = result.Edges.Single(e => e.Child.Name == "a1");
			Assert.AreEqual(rib.Points![1], rib.Points![3]);
			Assert.IsTrue(rib.Points![0] > rib.Points![2]);            // from the bone to the node on its left
		}

		// The cards lie as they do in a mind map, a group stands behind a brace, and only its ends are joined to it
		[TestMethod]
		public void Arrange_Bracket_SpansTheWholeSubtreeAndJoinsOnlyTheOuterChildren()
		{
			var result = Arrange(ThreeChildrenTree(), MindMapStructure.Bracket);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			// The cards lie where a mind map puts them
			var mindMap = Arrange(ThreeChildrenTree(), MindMapStructure.MindMap);
			var mindMapNodes = mindMap.Nodes.ToDictionary(n => n.Node.Name);
			Assert.AreEqual(mindMapNodes["a1"].X, nodes["a1"].X);
			Assert.AreEqual(mindMapNodes["a1"].Y, nodes["a1"].Y);

			// The brace of the root reaches from the top of everything below it to the bottom of it
			var brace = result.Edges.Single(e => e.Child.Name == "Root");
			Assert.AreEqual(MindMapEdgeKind.Brace, brace.Kind);
			Assert.AreEqual(nodes["a1"].CenterY, brace.Points![1]);     // the top of A's subtree
			Assert.AreEqual(nodes["c"].CenterY, brace.Points![2]);      // the bottom of the last child

			// The brace stands right at the children, and its tip points at the parent
			Assert.AreEqual(nodes["A"].X - 8, brace.Points![0]);
			Assert.AreEqual(nodes["Root"].X + nodes["Root"].Width + 6, brace.Points![3]);

			// Only the first and the last child of a group are joined to the brace
			Assert.AreEqual(2, result.Edges.Count(e => e.Child.Parent == result.Nodes[0].Node && e.Kind == MindMapEdgeKind.Polyline));
			Assert.IsFalse(result.Edges.Any(e => e.Child.Name == "b"));
		}

		// A group of one child has no height to span: the brace is a line from the tip to the child
		[TestMethod]
		public void Arrange_Bracket_DrawsALineForAGroupOfOneChild()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1")]);
			tree.ExpandLoadedFolders(2);

			var result = Arrange(tree, MindMapStructure.Bracket);
			var brace = result.Edges.Single(e => e.Child.Name == "A" && e.Kind == MindMapEdgeKind.Brace);

			Assert.AreEqual(MindMapEdgeKind.Brace, brace.Kind);
			Assert.AreEqual(brace.Points![1], brace.Points![2]);       // nothing to span
		}
	}
}
