// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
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

		private static MindMapZoomMetrics Zoom100 => MindMapZoomMetrics.Natural;

		[TestMethod]
		public void Step_GoesThroughTheStepsAndStopsAtBothEnds()
		{
			Assert.AreEqual(110d, MindMapZoomMetrics.Step(100, 1));
			Assert.AreEqual(90d, MindMapZoomMetrics.Step(100, -1));
			Assert.AreEqual(1000d, MindMapZoomMetrics.Step(1000, 1));
			Assert.AreEqual(10d, MindMapZoomMetrics.Step(10, -1));

			// A zoom that is not one of the steps goes to the nearest one in the direction it is asked to go
			Assert.AreEqual(150d, MindMapZoomMetrics.Step(137, 1));
			Assert.AreEqual(125d, MindMapZoomMetrics.Step(137, -1));
		}

		[TestMethod]
		public void Natural_IsTheSizeTheMapIsLaidOutAt()
		{
			var z = MindMapZoomMetrics.Natural;
			Assert.AreEqual(100, z.Percent);
			Assert.AreEqual(32, z.RowHeight);
			Assert.AreEqual(28, z.NodeHeight);
			Assert.AreEqual(14, z.FontSize);
			Assert.AreEqual(16, z.IconSize);
			Assert.AreEqual(56, z.ColumnGap);
			Assert.AreEqual(24, z.Padding);
			Assert.AreEqual(64, z.MinColumnWidth);
			Assert.AreEqual(240, z.MaxColumnWidth);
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

		[TestMethod]
		public void Arrange_WithHeights_RowsAreAsTallAsTheTallestNodePlusFour()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				node => node.Name switch { "Root" => 64, "A" => 46, _ => 28 });
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(44, nodes["a1"].Y);     // Center 58
			Assert.AreEqual(112, nodes["a2"].Y);    // Center 126
			Assert.AreEqual(180, nodes["b"].Y);     // Center 194
			Assert.AreEqual(69, nodes["A"].Y);      // Center 92, height 46
			Assert.AreEqual(111, nodes["Root"].Y);  // Center 143, height 64
			Assert.AreEqual(64, nodes["Root"].Height);
			Assert.AreEqual(46, nodes["A"].Height);
			Assert.AreEqual(460, result.Width);
			Assert.AreEqual(252, result.Height);    // 24 × 2 + 3 × 68
			Assert.AreEqual(3, result.LeafCount);
		}

		[TestMethod]
		public void Arrange_WithHeights_KeepsTheEdgesBetweenTheCenters()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				node => node.Name switch { "Root" => 64, "A" => 46, _ => 28 });
			var rootEdge = result.Edges.Single(e => e.Child.Name == "A");
			var childEdge = result.Edges.Single(e => e.Child.Name == "a1");

			Assert.AreEqual(124, rootEdge.X1);
			Assert.AreEqual(143, rootEdge.Y1);
			Assert.AreEqual(180, rootEdge.X2);
			Assert.AreEqual(92, rootEdge.Y2);
			Assert.AreEqual(280, childEdge.X1);
			Assert.AreEqual(92, childEdge.Y1);
			Assert.AreEqual(336, childEdge.X2);
			Assert.AreEqual(58, childEdge.Y2);
		}

		[TestMethod]
		public void Arrange_WithHeights_OrgChartAndFishboneStaySingleLine()
		{
			var tree = ThreeLevelTree();
			var orgChart = MindMapLayout.Arrange(tree, _ => 100, Zoom100, MindMapStructure.OrgChart, false, null);
			var orgChartWithHeights = MindMapLayout.Arrange(tree, _ => 100, Zoom100, MindMapStructure.OrgChart, false, null, _ => 64);
			var fishbone = MindMapLayout.Arrange(tree, _ => 100, Zoom100, MindMapStructure.Fishbone, false, null);
			var fishboneWithHeights = MindMapLayout.Arrange(tree, _ => 100, Zoom100, MindMapStructure.Fishbone, false, null, _ => 64);

			Assert.IsTrue(orgChartWithHeights.Nodes.All(n => n.Height == 28));
			Assert.AreEqual(orgChart.Width, orgChartWithHeights.Width);
			Assert.AreEqual(orgChart.Height, orgChartWithHeights.Height);
			Assert.IsTrue(fishboneWithHeights.Nodes.All(n => n.Height == 28));
			Assert.AreEqual(fishbone.Width, fishboneWithHeights.Width);
			Assert.AreEqual(fishbone.Height, fishboneWithHeights.Height);
		}

		[TestMethod]
		public void Arrange_Left_MirrorsTheRightLayout()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Left);
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(336, nodes["Root"].X);   // 460 - 24 - 100: the width of the map less the x and the width of the root
			Assert.AreEqual(180, nodes["A"].X);
			Assert.AreEqual(180, nodes["b"].X);
			Assert.AreEqual(24, nodes["a1"].X);
			Assert.AreEqual(24, nodes["a2"].X);
			Assert.AreEqual(26, nodes["a1"].Y);
			Assert.AreEqual(58, nodes["a2"].Y);
			Assert.AreEqual(90, nodes["b"].Y);
			Assert.AreEqual(42, nodes["A"].Y);
			Assert.AreEqual(66, nodes["Root"].Y);
			Assert.AreEqual(386, nodes["Root"].CenterX);

			// From the left edge of the root to the right edge of A
			var edge = result.Edges.Single(e => e.Child.Name == "A");
			Assert.AreEqual(336, edge.X1);
			Assert.AreEqual(80, edge.Y1);
			Assert.AreEqual(280, edge.X2);
			Assert.AreEqual(56, edge.Y2);
		}

		[TestMethod]
		public void Arrange_Left_KeepsTheSizeAndTheLeafCount()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Left);

			Assert.AreEqual(460, result.Width);
			Assert.AreEqual(144, result.Height);
			Assert.AreEqual(3, result.LeafCount);
		}

		// A stays on the right with a1 and a2, b moves to the left of the root
		[TestMethod]
		public void Arrange_Both_PutsTheRootBetweenTheSidesAndCentersIt()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Both, leftBranches: new[] { false, true });
			var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(180, nodes["Root"].X);   // 24 + 156: the padding and the width of the left side
			Assert.AreEqual(42, nodes["Root"].Y);    // Center 56 = 24 + 2 × 32 / 2
			Assert.AreEqual(336, nodes["A"].X);      // 280 + 56: the right edge of the root and the gap
			Assert.AreEqual(492, nodes["a1"].X);     // 280 + 56 + 100 + 56
			Assert.AreEqual(26, nodes["a1"].Y);
			Assert.AreEqual(58, nodes["a2"].Y);
			Assert.AreEqual(24, nodes["b"].X);       // 180 - 56 - 100: the left edge of the root, less the gap and the width
			Assert.AreEqual(42, nodes["b"].Y);       // Center 56: the left side lies (2 - 1) × 16 lower than its rows
			Assert.AreEqual(616, result.Width);      // 24 + 156 + 100 + 312 + 24
			Assert.AreEqual(112, result.Height);     // 24 × 2 + 2 × 32
			Assert.AreEqual(3, result.LeafCount);    // The leaves of both sides
		}

		[TestMethod]
		public void Arrange_Both_DrawsTheEdgesFromTheEdgeOfTheSide()
		{
			var result = MindMapLayout.Arrange(
				ThreeLevelTree(), _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Both, leftBranches: new[] { false, true });

			void AssertEdge(string child, double x1, double y1, double x2, double y2)
			{
				var edge = result.Edges.Single(e => e.Child.Name == child);
				Assert.AreEqual(x1, edge.X1);
				Assert.AreEqual(y1, edge.Y1);
				Assert.AreEqual(x2, edge.X2);
				Assert.AreEqual(y2, edge.Y2);
			}

			// The root joins A from its right edge and b from its left edge
			AssertEdge("A", 280, 56, 336, 56);
			AssertEdge("b", 180, 56, 124, 56);
			AssertEdge("a1", 436, 56, 492, 40);
			AssertEdge("a2", 436, 56, 492, 72);
		}

		[TestMethod]
		public void Arrange_Both_IgnoresRootAtTop()
		{
			var tree = ThreeLevelTree();
			var rootAtTop = MindMapLayout.Arrange(
				tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: true, null,
				growth: MindMapGrowthDirection.Both, leftBranches: new[] { false, true });
			var rootInTheMiddle = MindMapLayout.Arrange(
				tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Both, leftBranches: new[] { false, true });

			Assert.IsTrue(rootAtTop.Nodes.SequenceEqual(rootInTheMiddle.Nodes));
			Assert.IsTrue(rootAtTop.Edges.SequenceEqual(rootInTheMiddle.Edges));
			Assert.AreEqual(rootInTheMiddle.Width, rootAtTop.Width);
			Assert.AreEqual(rootInTheMiddle.Height, rootAtTop.Height);
		}

		[TestMethod]
		public void Arrange_Both_WithoutLeftBranches_KeepsEverythingOnTheRight()
		{
			// No list at all, an empty one, and one that does not fit the two branches of the root: the map grows
			// to the right. A list that fits lays the map out both ways, with or without a branch on the left
			IReadOnlyList<bool>?[] withoutALeftBranch = new IReadOnlyList<bool>?[] { null, (bool[])[], new[] { true } };
			var tree = ThreeLevelTree();

			foreach (var rootAtTop in new[] { false, true })
			{
				var right = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop);

				foreach (var leftBranches in withoutALeftBranch)
				{
					var result = MindMapLayout.Arrange(
						tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop, null,
						growth: MindMapGrowthDirection.Both, leftBranches: leftBranches);

					Assert.IsTrue(result.Nodes.SequenceEqual(right.Nodes));
					Assert.IsTrue(result.Edges.SequenceEqual(right.Edges));
					Assert.AreEqual(right.Width, result.Width);
					Assert.AreEqual(right.Height, result.Height);
					Assert.AreEqual(right.LeafCount, result.LeafCount);
				}
			}
		}

		// Every branch on the right, as in a folder of files under the caps: the map still grows both ways,
		// which puts the root at the padding and in the middle between the rows, and has no use for rootAtTop
		[TestMethod]
		public void Arrange_Both_WithEveryBranchOnTheRight_CentersTheRootBetweenTheRows()
		{
			var tree = ThreeLevelTree();
			bool[] everyBranchOnTheRight = [false, false];

			var rootAtTop = MindMapLayout.Arrange(
				tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: true, null,
				growth: MindMapGrowthDirection.Both, leftBranches: everyBranchOnTheRight);
			var result = MindMapLayout.Arrange(
				tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null,
				growth: MindMapGrowthDirection.Both, leftBranches: everyBranchOnTheRight);
			var root = result.Nodes[0];

			// The left side is empty, so the root lies at the padding, in the middle between the three rows
			// rather than on the row of the first child
			Assert.AreEqual(24, root.X);
			Assert.AreEqual(72, root.CenterY);
			Assert.AreEqual(460, result.Width);     // 24 + 0 + 100 + 312 + 24
			Assert.AreEqual(144, result.Height);    // 24 × 2 + 3 × 32
			Assert.AreEqual(3, result.LeafCount);

			// The branches lie where they do in a map that grows to the right, joined from the right edge of the root
			var right = MindMapLayout.Arrange(tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null);
			Assert.IsTrue(result.Nodes.Skip(1).SequenceEqual(right.Nodes.Skip(1)));

			// The root joins A from its right edge, in the middle between the rows
			var rootEdge = result.Edges.Single(e => e.Child.Name == "A");
			Assert.AreEqual(124, rootEdge.X1);
			Assert.AreEqual(72, rootEdge.Y1);
			Assert.AreEqual(180, rootEdge.X2);
			Assert.AreEqual(56, rootEdge.Y2);

			Assert.IsTrue(rootAtTop.Nodes.SequenceEqual(result.Nodes));
			Assert.IsTrue(rootAtTop.Edges.SequenceEqual(result.Edges));
			Assert.AreEqual(result.Width, rootAtTop.Width);
			Assert.AreEqual(result.Height, rootAtTop.Height);
		}

		// Only the mind map reads the direction and the sides of the branches
		[TestMethod]
		public void Arrange_OtherStructures_IgnoreTheDirectionAndTheSides()
		{
			var tree = ThreeLevelTree();
			bool[] oneBranchOnTheLeft = [true];

			// The points of a line are an array, which a record compares by reference
			static bool SameEdge(MindMapEdge first, MindMapEdge second)
				=> first with { Points = null } == second with { Points = null }
					&& (first.Points is null ? second.Points is null : second.Points is { } points && first.Points.SequenceEqual(points));

			foreach (var structure in new[] { MindMapStructure.OrgChart, MindMapStructure.Tree, MindMapStructure.Fishbone, MindMapStructure.Bracket })
			{
				var plain = MindMapLayout.Arrange(tree, _ => 100, Zoom100, structure, rootAtTop: true, null);
				var toTheLeft = MindMapLayout.Arrange(
					tree, _ => 100, Zoom100, structure, rootAtTop: true, null,
					growth: MindMapGrowthDirection.Left, leftBranches: oneBranchOnTheLeft);

				Assert.IsTrue(plain.Nodes.SequenceEqual(toTheLeft.Nodes), $"{structure}: the nodes differ");
				Assert.AreEqual(plain.Edges.Count, toTheLeft.Edges.Count, $"{structure}: the number of lines differs");
				Assert.IsTrue(plain.Edges.Zip(toTheLeft.Edges).All(pair => SameEdge(pair.First, pair.Second)), $"{structure}: the lines differ");
				Assert.AreEqual(plain.Width, toTheLeft.Width, $"{structure}: the width differs");
				Assert.AreEqual(plain.Height, toTheLeft.Height, $"{structure}: the height differs");
				Assert.AreEqual(plain.LeafCount, toTheLeft.LeafCount, $"{structure}: the leaf count differs");
			}
		}

		[TestMethod]
		public void Arrange_WithoutChildren_DrawsTheRootAtThePaddingInEveryDirection()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));

			foreach (var growth in new[] { MindMapGrowthDirection.Right, MindMapGrowthDirection.Left, MindMapGrowthDirection.Both })
			{
				var result = MindMapLayout.Arrange(
					tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null, growth: growth);

				Assert.AreEqual(1, result.Nodes.Count);
				Assert.AreEqual(24, result.Nodes[0].X);
			}
		}
	}
}
