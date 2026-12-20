// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapTimelineTests
	{
		private const MindMapTimelineOrientation Horizontal = MindMapTimelineOrientation.Horizontal;
		private const MindMapTimelineOrientation Vertical = MindMapTimelineOrientation.Vertical;
		private const MindMapTimelinePlacement Top = MindMapTimelinePlacement.Top;
		private const MindMapTimelinePlacement Bottom = MindMapTimelinePlacement.Bottom;
		private const MindMapTimelinePlacement Both = MindMapTimelinePlacement.Both;
		private const MindMapTimelineFlow Forward = MindMapTimelineFlow.Forward;
		private const MindMapTimelineFlow Backward = MindMapTimelineFlow.Backward;

		private static MindMapZoomMetrics Zoom => MindMapZoomMetrics.Natural;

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

		// Root (100) → a.txt (80), b.txt (120)
		private static MindMapTree TwoFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var a = File(@"C:\Root\a.txt");
			var b = File(@"C:\Root\b.txt");

			tree.SetChildren(tree.Root, [a, b]);

			return tree;
		}

		// Root (100) → f1.txt … f3.txt (80)
		private static MindMapTree ThreeFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 3).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			return tree;
		}

		// Root (100) → f1.txt … f9.txt (80), one more than the cap
		private static MindMapTree NineFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			return tree;
		}

		// Root (100) → f1.txt … f6.txt, 64 and 200 wide in turn
		private static MindMapTree SixFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 6).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			return tree;
		}

		// Root (100) → D (folder, 100) → d1, d2 (files, 100); D is expanded
		private static MindMapTree BlockTree()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\D")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\D\d1"), File(@"C:\Root\D\d2")]);
			tree.ExpandLoadedFolders(2);
			return tree;
		}

		// Root (100) → A (folder, 100) → a1, a2 and B (folder, 100) → b1 … b8, all files 100; both are expanded
		private static MindMapTree TwoBlocks()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), Folder(@"C:\Root\B")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2")]);
			tree.SetChildren(tree.Root.Children[1], Enumerable.Range(1, 8).Select(i => File($@"C:\Root\B\b{i}")).ToList());
			tree.ExpandLoadedFolders(2);
			return tree;
		}

		// The narrow cards carry a wide time and the wide ones a narrow one
		private static bool IsNarrow(MindMapNode node)
			=> node.Name is "f1.txt" or "f3.txt" or "f5.txt";

		private static double WidthOf(MindMapNode node)
			=> node.Name == "Root" ? 100 : node.Name == "a.txt" ? 80 : node.Name == "b.txt" ? 120 : 80;

		private static double WidthOfSix(MindMapNode node)
			=> node.Name == "Root" ? 100 : IsNarrow(node) ? 64 : 200;

		private static double LabelOfSix(MindMapNode node)
			=> IsNarrow(node) ? 120 : 20;

		private static MindMapLayoutResult Arrange(
			MindMapTree tree,
			MindMapTimelineOrientation orientation = Horizontal,
			MindMapTimelinePlacement placement = Both,
			MindMapTimelineFlow flow = Forward,
			Func<MindMapNode, double>? naturalWidth = null,
			Func<MindMapNode, double>? labelWidth = null)
			=> MindMapLayout.Arrange(tree, naturalWidth ?? WidthOf, Zoom, orientation, placement, flow, labelWidth ?? (_ => 40));

		// The cards by name; a show-more row has no name and is left out
		private static Dictionary<string, MindMapNodeLayout> Cards(MindMapLayoutResult result)
			=> result.Nodes.Where(n => !n.Node.IsMore).ToDictionary(n => n.Node.Name);

		private static IEnumerable<(MindMapTimelineOrientation Orientation, MindMapTimelinePlacement Placement, MindMapTimelineFlow Flow)> EveryOption()
		{
			foreach (var orientation in new[] { Horizontal, Vertical })
				foreach (var placement in new[] { Top, Bottom, Both })
					foreach (var flow in new[] { Forward, Backward })
						yield return (orientation, placement, flow);
		}

		private static void AssertLabel(MindMapLayoutResult result, string name, double x, double y, double width, double height, bool alignEnd)
		{
			var label = result.Labels!.Single(l => l.Node.Name == name);

			Assert.AreEqual(x, label.X);
			Assert.AreEqual(y, label.Y);
			Assert.AreEqual(width, label.Width);
			Assert.AreEqual(height, label.Height);
			Assert.AreEqual(alignEnd, label.AlignEnd);
		}

		private static void AssertLine(MindMapLayoutResult result, string child, params double[] points)
		{
			var edge = result.Edges.Single(e => e.Child.Name == child);

			Assert.AreEqual(MindMapEdgeKind.Polyline, edge.Kind);
			CollectionAssert.AreEqual(points, edge.Points);
		}

		// The ticks of the items on the axis, which is where their connectors leave the axis
		private static List<double> Ticks(MindMapLayoutResult result, bool vertical)
			=> result.Edges.Where(e => e.Kind == MindMapEdgeKind.Polyline).Select(e => e.Points![vertical ? 1 : 0]).ToList();

		private static MindMapEdge AxisOf(MindMapLayoutResult result)
			=> result.Edges.Single(e => e.Kind == MindMapEdgeKind.Axis);

		// The points of a line differ from those of another by their values, not by their array
		private static bool SameEdge(MindMapEdge first, MindMapEdge second)
			=> first with { Points = null } == second with { Points = null }
				&& (first.Points is null ? second.Points is null : second.Points is { } points && first.Points.SequenceEqual(points));

		private static void AssertSameLayout(MindMapLayoutResult first, MindMapLayoutResult second)
		{
			Assert.IsTrue(first.Nodes.SequenceEqual(second.Nodes), "the cards differ");
			Assert.AreEqual(first.Edges.Count, second.Edges.Count);
			Assert.IsTrue(first.Edges.Zip(second.Edges).All(pair => SameEdge(pair.First, pair.Second)), "the lines differ");
			Assert.IsTrue(first.Labels!.SequenceEqual(second.Labels!));
			Assert.AreEqual(first.Width, second.Width);
			Assert.AreEqual(first.Height, second.Height);
			Assert.AreEqual(first.LeafCount, second.LeafCount);
		}

		// Whether the label and the rectangle share more than an edge
		private static bool Touches(MindMapLabel label, double x, double y, double width, double height)
			=> label.X < x + width && label.X + label.Width > x && label.Y < y + height && label.Y + label.Height > y;

		// Whether two cards of the map lie on each other: the names of the first pair that does, or nothing
		private static string CardsOnEachOther(MindMapLayoutResult result)
		{
			foreach (var (first, second) in result.Nodes.SelectMany(first => result.Nodes.Where(second => second.Node.Index > first.Node.Index), (first, second) => (first, second)))
			{
				if (first.X < second.X + second.Width && first.X + first.Width > second.X && first.Y < second.Y + second.Height && first.Y + first.Height > second.Y)
					return $"{first.Node.Name} lies on {second.Node.Name}";
			}

			return string.Empty;
		}

		// Whether a straight piece of a line runs through the label; one along an edge of it stays outside
		private static bool Crosses(MindMapLabel label, double x1, double y1, double x2, double y2)
			=> Math.Min(x1, x2) < label.X + label.Width && Math.Max(x1, x2) > label.X
				&& Math.Min(y1, y2) < label.Y + label.Height && Math.Max(y1, y2) > label.Y;

		// Every time lies clear of every card, every straight line of the map and every other time
		private static void AssertTimesAreClear(MindMapLayoutResult result)
		{
			var straight = result.Edges.Where(e => e.Kind is MindMapEdgeKind.Polyline or MindMapEdgeKind.Axis).ToList();

			foreach (var label in result.Labels!)
			{
				foreach (var card in result.Nodes)
					Assert.IsFalse(Touches(label, card.X, card.Y, card.Width, card.Height), $"The time of {label.Node.Name} touches the card of {card.Node.Name}.");

				foreach (var edge in straight)
				{
					var points = edge.Points!;

					for (var i = 0; i + 3 < points.Length; i += 2)
						Assert.IsFalse(Crosses(label, points[i], points[i + 1], points[i + 2], points[i + 3]), $"The time of {label.Node.Name} touches the line of {edge.Child.Name}.");
				}

				foreach (var other in result.Labels!)
				{
					if (!ReferenceEquals(other, label))
						Assert.IsFalse(Touches(label, other.X, other.Y, other.Width, other.Height), $"The time of {label.Node.Name} touches the time of {other.Node.Name}.");
				}
			}
		}

		[TestMethod]
		public void Arrange_Timeline_Horizontal_PutsTheRootAtTheHeadAndTheNewestNext()
		{
			var tree = TwoFiles();
			var result = Arrange(tree);
			var cards = Cards(result);

			Assert.AreEqual(24, cards["Root"].X);
			Assert.AreEqual(62, cards["Root"].Y);     // 中心 76 = axisY
			Assert.AreEqual(140, cards["a.txt"].X);   // 24 + 100 + 16
			Assert.AreEqual(24, cards["a.txt"].Y);    // 上侧：块底 76 − 24
			Assert.AreEqual(178, cards["b.txt"].X);
			Assert.AreEqual(100, cards["b.txt"].Y);   // 下侧：块顶 76 + 24
			Assert.AreEqual(322, result.Width);
			Assert.AreEqual(152, result.Height);      // 24 + 52 + 52 + 24
			Assert.AreEqual(2, result.LeafCount);

			// The times lie beside the ticks, between the axis and the cards
			AssertLabel(result, "a.txt", 184, 56, 40, 16, alignEnd: false);
			AssertLabel(result, "b.txt", 242, 80, 40, 16, alignEnd: false);

			// The axis runs from behind the root past the last time, and a connector joins each tick to its card
			var axis = AxisOf(result);
			Assert.AreSame(tree.Root, axis.Child);
			CollectionAssert.AreEqual(new[] { 124d, 76, 286, 76 }, axis.Points);
			AssertLine(result, "a.txt", 180, 76, 180, 52);
			AssertLine(result, "b.txt", 238, 76, 238, 100);

			// The structure of the tree draws the same cards; its items carry no time, and the axis ends sooner
			var structure = MindMapLayout.Arrange(tree, WidthOf, Zoom, MindMapStructure.Timeline, rootAtTop: false);

			Assert.IsTrue(structure.Nodes.SequenceEqual(result.Nodes));
			Assert.AreEqual(0, structure.Labels!.Count);
			Assert.IsTrue(AxisOf(structure).Points![2] < axis.Points![2]);
		}

		[TestMethod]
		public void Arrange_Timeline_Horizontal_KeepsTheTicksIncreasing()
		{
			var ticks = Ticks(Arrange(TwoFiles()), vertical: false);

			CollectionAssert.AreEqual(new[] { 180d, 238 }, ticks);

			// A wide pair of cards keeps more room than two ticks need at least, whichever side each card is on
			var tree = SixFiles();

			foreach (var placement in new[] { Top, Bottom, Both })
			{
				ticks = Ticks(Arrange(tree, Horizontal, placement, Forward, WidthOfSix, LabelOfSix), vertical: false);

				Assert.AreEqual(6, ticks.Count);
				for (var i = 1; i < ticks.Count; i++)
					Assert.IsTrue(ticks[i] - ticks[i - 1] >= 28, $"{placement}: the ticks {ticks[i - 1]} and {ticks[i]} are too close");
			}
		}

		[TestMethod]
		public void Arrange_Timeline_Horizontal_KeepsTheLabelsClearOfTheCardsAndTheLines()
		{
			AssertTimesAreClear(Arrange(TwoFiles()));

			// Narrow cards with wide times and wide cards with narrow ones, on one side and on both
			var tree = SixFiles();

			foreach (var placement in new[] { Top, Bottom, Both })
				AssertTimesAreClear(Arrange(tree, Horizontal, placement, Forward, WidthOfSix, LabelOfSix));
		}

		[TestMethod]
		public void Arrange_Timeline_Horizontal_PutsTheShowMoreRowsAfterTheAxis()
		{
			var result = Arrange(NineFiles());
			var axis = AxisOf(result);
			var more = result.Nodes.Single(n => n.Node.IsMore);

			// The eighth tick is at 516 and its time reaches 564, which ends the axis
			Assert.AreEqual(564, axis.Points![2]);
			Assert.AreEqual(axis.Points[2] + 16, more.X);
			Assert.AreEqual(580, more.X);
			Assert.AreEqual(76, more.CenterY);
			Assert.IsTrue(result.Nodes.Where(n => !n.Node.IsMore).All(n => more.X > n.X + n.Width), "the row lies right of every card");

			// A show-more row of folders and one of files go on one behind the other
			var both = new MindMapTree(Folder(@"C:\Root"));
			var folders = Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList();
			var files = Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList();
			both.SetChildren(both.Root, [.. folders, .. files]);

			result = Arrange(both, naturalWidth: WidthOf);
			var rows = result.Nodes.Where(n => n.Node.IsMore).ToList();

			Assert.AreEqual(2, rows.Count);
			Assert.AreEqual(AxisOf(result).Points![2] + 16, rows[0].X);
			Assert.AreEqual(rows[0].X + rows[0].Width + 16, rows[1].X);
			Assert.AreEqual(rows[0].CenterY, rows[1].CenterY);
		}

		[TestMethod]
		public void Arrange_Timeline_Horizontal_PlacementTopAndBottomKeepEverythingOnOneSide()
		{
			var top = Arrange(TwoFiles(), Horizontal, Top);
			var bottom = Arrange(TwoFiles(), Horizontal, Bottom);

			Assert.AreEqual(24, top.Nodes[1].Y);
			Assert.AreEqual(24, top.Nodes[2].Y);
			Assert.AreEqual(140, top.Nodes[1].X);
			Assert.AreEqual(236, top.Nodes[2].X);
			Assert.AreEqual(76, top.Nodes[0].CenterY);
			Assert.AreEqual(380, top.Width);
			Assert.AreEqual(114, top.Height);

			Assert.AreEqual(62, bottom.Nodes[1].Y);
			Assert.AreEqual(62, bottom.Nodes[2].Y);
			Assert.AreEqual(140, bottom.Nodes[1].X);
			Assert.AreEqual(236, bottom.Nodes[2].X);
			Assert.AreEqual(38, bottom.Nodes[0].CenterY);
			Assert.AreEqual(380, bottom.Width);
			Assert.AreEqual(114, bottom.Height);

			// The times follow their cards to the side the axis keeps free
			Assert.IsTrue(top.Labels!.All(label => label.Y + label.Height <= top.Nodes[0].CenterY));
			Assert.IsTrue(bottom.Labels!.All(label => label.Y >= bottom.Nodes[0].CenterY));
		}

		[TestMethod]
		public void Arrange_Timeline_IsTheSameForATreeThatDidNotChange()
		{
			var files = TwoFiles();
			var block = BlockTree();

			AssertSameLayout(Arrange(files), Arrange(files));
			AssertSameLayout(Arrange(block, Vertical, Bottom, Backward, _ => 100), Arrange(block, Vertical, Bottom, Backward, _ => 100));
		}

		[TestMethod]
		public void IsLeftBranch_TakesTurnsBetweenTheSidesOfAnUprightAxis()
		{
			var tree = ThreeFiles();
			var files = tree.Root.Children!;

			// The first side is the right of an upright axis, and time that runs from the bottom to the
			// top changes nothing about the sides
			foreach (var flow in new[] { Forward, Backward })
				CollectionAssert.AreEqual(new[] { false, true, false }, files.Select(file => MindMapLayout.IsLeftBranch(tree, file, Vertical, Both, flow)).ToArray());

			// On an axis that runs from side to side every block grows the way the axis runs
			Assert.IsTrue(files.All(file => !MindMapLayout.IsLeftBranch(tree, file, Horizontal, Both, Forward)));
		}

		[TestMethod]
		public void IsLeftBranch_PutsEveryBranchOnTheLeftWhereTheItemsStandOnTheLeftOfAnUprightAxis()
		{
			var tree = ThreeFiles();

			// The second side of an upright axis is the left, which takes every item where that is asked
			Assert.IsTrue(tree.Root.Children!.All(file => MindMapLayout.IsLeftBranch(tree, file, Vertical, Bottom, Forward)));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, tree.Root, Vertical, Bottom, Forward));
			Assert.IsTrue(tree.Root.Children!.All(file => !MindMapLayout.IsLeftBranch(tree, file, Vertical, Top, Forward)));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, tree.Root, Vertical, Top, Forward));

			// The second side of an axis that runs from side to side is below it, where the blocks grow to the right
			Assert.IsTrue(tree.Root.Children!.All(file => !MindMapLayout.IsLeftBranch(tree, file, Horizontal, Bottom, Forward)));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, tree.Root, Horizontal, Bottom, Forward));
		}

		[TestMethod]
		public void IsLeftBranch_PutsEveryBranchOnTheLeftWhereTimeRunsFromTheRightToLeft()
		{
			var tree = ThreeFiles();

			foreach (var placement in new[] { Top, Bottom, Both })
				Assert.IsTrue(tree.Root.Children!.All(file => MindMapLayout.IsLeftBranch(tree, file, Horizontal, placement, Backward)), $"{placement}");

			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, tree.Root, Horizontal, Both, Backward));
		}

		[TestMethod]
		public void IsLeftBranch_GivesTheShowMoreRowTheSideOfTheLastRealItem()
		{
			var tree = NineFiles();
			var shown = tree.GetShownChildren(tree.Root);

			// The eighth file takes the left of an upright axis, and the row that shows more goes with it
			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, shown[7], Vertical, Both, Forward));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, shown[^1], Vertical, Both, Forward));
			Assert.IsTrue(shown.All(node => !MindMapLayout.IsLeftBranch(tree, node, Vertical, Top, Forward)));
		}

		[TestMethod]
		public void IsLeftBranch_FollowsTheAxisItem_AndTheRootRule()
		{
			var tree = BlockTree();
			var d = tree.Root.Children![0];
			var root = tree.Root;

			// Whatever an item on the axis shows hangs below it on its side
			foreach (var (orientation, placement, flow) in EveryOption())
			{
				var left = MindMapLayout.IsLeftBranch(tree, d, orientation, placement, flow);

				Assert.AreEqual(left, MindMapLayout.IsLeftBranch(tree, d.Children![0], orientation, placement, flow), $"{orientation} {placement} {flow}");
				Assert.AreEqual(left, MindMapLayout.IsLeftBranch(tree, d.Children[1], orientation, placement, flow), $"{orientation} {placement} {flow}");
			}

			// The root: to the left where time runs from the right and where every item stands on the bottom
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, root, Horizontal, Both, Forward));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, root, Horizontal, Both, Backward));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(tree, root, Vertical, Bottom, Forward));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, root, Vertical, Top, Forward));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, root, Vertical, Both, Forward));

			// A card on the bottom of a horizontal axis shows its children to the right like every other
			var files = TwoFiles();
			Assert.IsFalse(MindMapLayout.IsLeftBranch(files, files.Root.Children![1], Horizontal, Both, Forward));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(files, files.Root.Children[1], Horizontal, Both, Backward));
			Assert.IsTrue(MindMapLayout.IsLeftBranch(files, files.Root.Children[1], Vertical, Both, Forward));

			// A node the tree does not hold
			var elsewhere = new MindMapTree(Folder(@"C:\Elsewhere"));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, elsewhere.Root, Horizontal, Both, Backward));
			Assert.IsFalse(MindMapLayout.IsLeftBranch(tree, elsewhere.Root, Vertical, Bottom, Forward));
		}

		[TestMethod]
		public void Arrange_Timeline_Vertical_PutsTheRootOnTopAndAlternatesTheSides()
		{
			var result = Arrange(TwoFiles(), Vertical);
			var cards = Cards(result);

			Assert.AreEqual(118, cards["Root"].X);   // 中心 168 = axisX
			Assert.AreEqual(24, cards["Root"].Y);
			Assert.AreEqual(192, cards["a.txt"].X);  // 右侧：轴 + 24
			Assert.AreEqual(76, cards["a.txt"].Y);   // 24 + 28 + 16 + 8
			Assert.AreEqual(24, cards["b.txt"].X);   // 左侧：168 − 24 − 120
			Assert.AreEqual(104, cards["b.txt"].Y);
			Assert.AreEqual(296, result.Width);      // 24 + 144 + 104 + 24
			Assert.AreEqual(158, result.Height);     // 134 + 24

			// The first card takes the right, the second the left; the times lie above them against the axis
			AssertLabel(result, "a.txt", 172, 56, 40, 16, alignEnd: false);
			AssertLabel(result, "b.txt", 124, 84, 40, 16, alignEnd: true);

			CollectionAssert.AreEqual(new[] { 168d, 52, 168, 134 }, AxisOf(result).Points);
			AssertLine(result, "a.txt", 168, 90, 192, 90);
			AssertLine(result, "b.txt", 168, 118, 144, 118);

			var ticks = Ticks(result, vertical: true);

			CollectionAssert.AreEqual(new[] { 90d, 118 }, ticks);

			// Wide times, narrow cards and both sides keep clear here too
			AssertTimesAreClear(result);

			foreach (var placement in new[] { Top, Bottom, Both })
			{
				var six = Arrange(SixFiles(), Vertical, placement, Forward, WidthOfSix, LabelOfSix);
				AssertTimesAreClear(six);

				ticks = Ticks(six, vertical: true);
				for (var i = 1; i < ticks.Count; i++)
					Assert.IsTrue(ticks[i] - ticks[i - 1] >= 28, $"{placement}: the ticks {ticks[i - 1]} and {ticks[i]} are too close");
			}
		}

		[TestMethod]
		public void Arrange_Timeline_Backward_IsTheMirrorOfForward()
		{
			var forward = Arrange(TwoFiles(), Horizontal, Both, Forward);
			var backward = Arrange(TwoFiles(), Horizontal, Both, Backward);
			var cards = Cards(backward);

			// The size stays; every x is measured from the right
			Assert.AreEqual(322, backward.Width);
			Assert.AreEqual(152, backward.Height);
			Assert.AreEqual(forward.Width, backward.Width);
			Assert.AreEqual(forward.Height, backward.Height);
			Assert.AreEqual(198, cards["Root"].X);
			Assert.AreEqual(102, cards["a.txt"].X);
			Assert.AreEqual(24, cards["b.txt"].X);
			Assert.AreEqual(24, cards["a.txt"].Y);
			Assert.AreEqual(100, cards["b.txt"].Y);

			CollectionAssert.AreEqual(new[] { 198d, 76, 36, 76 }, AxisOf(backward).Points);
			AssertLine(backward, "a.txt", 142, 76, 142, 52);
			AssertLine(backward, "b.txt", 84, 76, 84, 100);

			// The times stay beside their ticks and are now aligned to the right
			AssertLabel(backward, "a.txt", 98, 56, 40, 16, alignEnd: true);
			AssertLabel(backward, "b.txt", 40, 80, 40, 16, alignEnd: true);

			AssertTimesAreClear(backward);
		}

		[TestMethod]
		public void Arrange_Timeline_BackwardVertical_IsTheMirrorOfForward()
		{
			var forward = Arrange(TwoFiles(), Vertical, Both, Forward);
			var backward = Arrange(TwoFiles(), Vertical, Both, Backward);
			var cards = Cards(backward);

			Assert.AreEqual(296, backward.Width);
			Assert.AreEqual(158, backward.Height);
			Assert.AreEqual(forward.Width, backward.Width);
			Assert.AreEqual(forward.Height, backward.Height);
			Assert.AreEqual(106, cards["Root"].Y);
			Assert.AreEqual(54, cards["a.txt"].Y);
			Assert.AreEqual(26, cards["b.txt"].Y);
			Assert.AreEqual(118, cards["Root"].X);
			Assert.AreEqual(192, cards["a.txt"].X);
			Assert.AreEqual(24, cards["b.txt"].X);

			CollectionAssert.AreEqual(new[] { 168d, 106, 168, 24 }, AxisOf(backward).Points);
			AssertLine(backward, "a.txt", 168, 68, 192, 68);
			AssertLine(backward, "b.txt", 168, 40, 144, 40);

			// The sides stay, so the times are aligned the way they were
			AssertLabel(backward, "a.txt", 172, 86, 40, 16, alignEnd: false);
			AssertLabel(backward, "b.txt", 124, 58, 40, 16, alignEnd: true);

			AssertTimesAreClear(backward);
		}

		[TestMethod]
		public void Arrange_Timeline_Block_GrowsLikeTheMindMap()
		{
			var tree = BlockTree();
			var result = Arrange(tree, naturalWidth: _ => 100);
			var cards = Cards(result);

			// The block of D is as tall as two rows, which moves the axis down to 112; D stands in the middle of its rows
			Assert.AreEqual(140, cards["D"].X);
			Assert.AreEqual(42, cards["D"].Y);
			Assert.AreEqual(296, cards["d1"].X);
			Assert.AreEqual(26, cards["d1"].Y);
			Assert.AreEqual(296, cards["d2"].X);
			Assert.AreEqual(58, cards["d2"].Y);
			Assert.AreEqual(150, result.Height);    // 24 + 88 + 14 + 24
			Assert.AreEqual(2, result.LeafCount);   // d1 and d2: the root and D show children

			// Curves join D to its children, from its right edge to their left edge
			var toD1 = result.Edges.Single(e => e.Child.Name == "d1");
			var toD2 = result.Edges.Single(e => e.Child.Name == "d2");

			Assert.AreEqual(MindMapEdgeKind.Curve, toD1.Kind);
			Assert.AreEqual(240, toD1.X1);
			Assert.AreEqual(56, toD1.Y1);
			Assert.AreEqual(296, toD1.X2);
			Assert.AreEqual(40, toD1.Y2);
			Assert.AreEqual(MindMapEdgeKind.Curve, toD2.Kind);
			Assert.AreEqual(240, toD2.X1);
			Assert.AreEqual(56, toD2.Y1);
			Assert.AreEqual(296, toD2.X2);
			Assert.AreEqual(72, toD2.Y2);

			// The connector of D runs from the axis to the edge of its card that faces it, between the rows
			// of its children; the time lies beside it
			AssertLine(result, "D", 190, 112, 190, 70);
			AssertTimesAreClear(result);

			// Only D, the item on the axis, has a time
			Assert.AreEqual(1, result.Labels!.Count);
			Assert.AreEqual("D", result.Labels[0].Node.Name);

			// The block holds its nodes the way a mind map does: a column per level, D between its children
			var map = MindMapLayout.Arrange(tree, _ => 100, Zoom, MindMapStructure.MindMap, rootAtTop: false).Nodes.ToDictionary(n => n.Node.Name);

			Assert.AreEqual(map["d1"].X - map["D"].X, cards["d1"].X - cards["D"].X);
			Assert.AreEqual(map["d2"].Y - map["D"].Y, cards["d2"].Y - cards["D"].Y);
			Assert.AreEqual(map["d1"].Y - map["D"].Y, cards["d1"].Y - cards["D"].Y);
		}

		[TestMethod]
		public void Arrange_Timeline_Block_OnTheLeftSide_IsMirrored()
		{
			var tree = BlockTree();
			var result = Arrange(tree, Vertical, Bottom, Forward, _ => 100);
			var cards = Cards(result);
			var d = cards["D"];
			var d1 = cards["d1"];
			var d2 = cards["d2"];

			// The children stand left of their parent, a column away
			Assert.IsTrue(d1.X + d1.Width < d.X, "d1 lies left of D");
			Assert.IsTrue(d2.X + d2.Width < d.X, "d2 lies left of D");
			Assert.AreEqual(d.X - (d1.X + d1.Width), 56);

			// The curve leaves the left edge of D and reaches the right edge of d1
			var edge = result.Edges.Single(e => e.Child.Name == "d1");

			Assert.AreEqual(MindMapEdgeKind.Curve, edge.Kind);
			Assert.AreEqual(d.X, edge.X1);
			Assert.AreEqual(d.CenterY, edge.Y1);
			Assert.AreEqual(d1.X + d1.Width, edge.X2);
			Assert.AreEqual(d1.CenterY, edge.Y2);

			// D keeps the middle between its children, and the block ends a stem left of the axis at the card of D
			Assert.IsTrue(d1.CenterY < d.CenterY && d.CenterY < d2.CenterY);
			Assert.AreEqual(AxisOf(result).Points![0] - 24, d.X + d.Width);
			Assert.AreEqual(16, d.Y - d1.Y);
			AssertTimesAreClear(result);
		}

		[TestMethod]
		public void Arrange_Timeline_Block_StaysOnItsSideOfTheAxis()
		{
			var tree = BlockTree();
			var names = new[] { "D", "d1", "d2" };

			// A horizontal axis: the branch of D stands above the axis, a stem away from it
			var result = Arrange(tree, naturalWidth: _ => 100);
			var cards = Cards(result);
			var axisY = result.Nodes[0].CenterY;

			foreach (var name in names)
				Assert.IsTrue(cards[name].Y + cards[name].Height <= axisY - 24, $"{name} reaches down to the axis");

			// An upright axis with every item on its bottom, which is the left: the branch stays left of the stem
			result = Arrange(tree, Vertical, Bottom, Forward, _ => 100);
			cards = Cards(result);
			var axisX = AxisOf(result).Points![0];

			foreach (var name in names)
				Assert.IsTrue(cards[name].X + cards[name].Width <= axisX - 24, $"{name} reaches across the axis");

			// Both sides: D is the first item and takes the right, where its branch stays beyond the stem
			result = Arrange(tree, Vertical, Both, Forward, _ => 100);
			cards = Cards(result);
			axisX = AxisOf(result).Points![0];

			foreach (var name in names)
				Assert.IsTrue(cards[name].X >= axisX + 24, $"{name} reaches across the axis");
		}

		[TestMethod]
		public void Arrange_Timeline_Vertical_KeepsTheBlocksOfASideApartAndInsideTheMap()
		{
			// Both folders stand on the right of an upright axis. The card of a folder that shows children
			// lies between their rows, so its block reaches as far above the card as below it
			var result = Arrange(TwoBlocks(), Vertical, Top, Forward, _ => 100);
			var cards = Cards(result);

			// The first block starts below the room of a label, and the second one a sibling gap below the first
			Assert.AreEqual(78, cards["a1"].Y);
			Assert.AreEqual(94, cards["A"].Y);
			Assert.AreEqual(166, cards["b1"].Y);
			Assert.AreEqual(278, cards["B"].Y);
			Assert.AreEqual(444, result.Height);    // 420 + 24

			// On either side, mirrored or not, and whichever way time runs: no card lies on another or
			// outside the map, and the times stay clear
			foreach (var placement in new[] { Top, Bottom, Both })
			{
				foreach (var flow in new[] { Forward, Backward })
				{
					result = Arrange(TwoBlocks(), Vertical, placement, flow, _ => 100);

					Assert.AreEqual(string.Empty, CardsOnEachOther(result), $"{placement} {flow}");
					Assert.IsTrue(result.Nodes.All(node => node.Y >= 0 && node.Y + node.Height <= result.Height), $"{placement} {flow}: a card reaches outside the map");
					AssertTimesAreClear(result);
				}
			}
		}

		[TestMethod]
		public void RefreshChildren_OfTheSameListing_TakesTheItemsOnlyWhenAsked_AndKeepsTheNodes()
		{
			var tree = BlockTree();
			var d = tree.Root.Children![0];
			var before = d.Item;
			var listed = new[] { Folder(@"C:\Root\D") };

			// Not asked, the nodes go on holding the items the rows show, the way they always did
			Assert.IsFalse(tree.RefreshChildren(tree.Root, listed));
			Assert.AreSame(before, tree.Root.Children![0].Item);
			Assert.IsNull(tree.Find(listed[0]));

			// A timeline asks for the items of the listing, which hold the times it writes on its axis: the
			// node stays, with what it loaded and whether it is open, and the order is still the same
			Assert.IsFalse(tree.RefreshChildren(tree.Root, listed, takeItems: true));

			Assert.AreSame(d, tree.Root.Children[0]);
			Assert.AreSame(listed[0], d.Item);
			Assert.IsTrue(d.IsLoaded);
			Assert.IsTrue(d.IsExpanded);
			Assert.AreSame(d, tree.Find(listed[0]));
			Assert.IsNull(tree.Find(before));
			CollectionAssert.AreEqual(new[] { "Root", "D", "d1", "d2" }, tree.Visible.Select(n => n.Name).ToArray());
		}
	}
}
