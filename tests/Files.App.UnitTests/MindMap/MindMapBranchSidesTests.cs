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
	public sealed class MindMapBranchSidesTests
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

		// Root → D1 (folder), D2 (folder), f (file); D1 → Sub (folder), a2; Sub → s1; D2 → b1. Every folder is expanded
		private static MindMapTree ThreeBranchTree()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, new[] { Folder(@"C:\Root\D1"), Folder(@"C:\Root\D2"), File(@"C:\Root\f.txt") });
			tree.SetChildren(tree.Root.Children![0], new[] { Folder(@"C:\Root\D1\Sub"), File(@"C:\Root\D1\a2.txt") }, expand: true);
			tree.SetChildren(tree.Root.Children[0].Children![0], new[] { File(@"C:\Root\D1\Sub\s1.txt") }, expand: true);
			tree.SetChildren(tree.Root.Children[1], new[] { File(@"C:\Root\D2\b1.txt") }, expand: true);
			return tree;
		}

		// The sides of the branches of the root: the first <paramref name="right"/> of them on the right, the others on the left
		private static bool[] Sides(int right, int left)
			=> [.. Enumerable.Repeat(false, right), .. Enumerable.Repeat(true, left)];

		[TestMethod]
		public void Of_BalancesTheBranchesByTheirRows()
		{
			// D1 takes the rows of s1 and a2, D2 and f one each: D1 alone on the right balances the other two
			var sides = new MindMapBranchSides().Of(ThreeBranchTree());

			CollectionAssert.AreEqual(new[] { false, true, true }, sides.ToArray());
		}

		[TestMethod]
		public void Of_TakesTheLargerSplitOnATie()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, new[] { File(@"C:\Root\a.txt"), File(@"C:\Root\b.txt"), File(@"C:\Root\c.txt") });

			// One file against two and two against one differ alike: the larger half goes right
			var sides = new MindMapBranchSides().Of(tree);

			CollectionAssert.AreEqual(new[] { false, false, true }, sides.ToArray());
		}

		[TestMethod]
		public void Of_PutsASingleBranchOnTheRight()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var branchSides = new MindMapBranchSides();

			// Nothing to split before the root lists its children
			Assert.AreEqual(0, branchSides.Of(tree).Count);

			tree.SetChildren(tree.Root, new[] { Folder(@"C:\Root\D1") });
			tree.SetChildren(tree.Root.Children![0], new[] { File(@"C:\Root\D1\a1.txt"), File(@"C:\Root\D1\a2.txt") }, expand: true);

			// However many rows it takes, a lone branch stays on the right
			CollectionAssert.AreEqual(new[] { false }, branchSides.Of(tree).ToArray());
		}

		[TestMethod]
		public void Of_KeepsTheSidesWhileTheRootChildrenStayTheSame()
		{
			// Root → D1 (folder), D2 (folder), f1…f9 (files); D1 → a1, a2; D2 → b1. The folders are expanded
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var items = new List<ListedItem> { Folder(@"C:\Root\D1"), Folder(@"C:\Root\D2") };
			items.AddRange(Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")));
			tree.SetChildren(tree.Root, items);
			tree.SetChildren(tree.Root.Children![0], new[] { File(@"C:\Root\D1\a1.txt"), File(@"C:\Root\D1\a2.txt") }, expand: true);
			tree.SetChildren(tree.Root.Children[1], new[] { File(@"C:\Root\D2\b1.txt") }, expand: true);
			var children = tree.Root.Children!;

			var branchSides = new MindMapBranchSides();

			// D1 takes two rows, D2 and every file one: the first five branches take as many rows as the last six
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			// The side every child of the root was given then, f9 included, which the file cap withholds
			var first = children.Select((branch, index) => (branch, left: index >= 5)).ToDictionary(p => p.branch, p => p.left);

			// Every real child the root shows keeps its side, and the sides still fit the shown children one to one
			void AssertSidesKept()
			{
				var shown = tree.GetShownChildren(tree.Root);
				var sides = branchSides.Of(tree);
				Assert.AreEqual(shown.Count, sides.Count);
				for (var i = 0; i < shown.Count; i++)
				{
					if (!shown[i].IsMore)
						Assert.AreEqual(first[shown[i]], sides[i]);
				}
			}

			var d1 = children[0];

			// Collapsed, D1 would weigh a single row and a new split would move f4 over to the right
			tree.Toggle(d1);
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			// Listed again, the other way round
			tree.RefreshChildren(d1, new[] { File(@"C:\Root\D1\a2.txt"), File(@"C:\Root\D1\a1.txt") });
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			tree.CollapseAll();
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			// Under a cap of three files the root shows f1…f3, and its show-more row follows f3
			tree.SetFileCap(3);
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(6, 0), branchSides.Of(tree).ToArray());

			// Revealed, f9 takes the side it was given while it was withheld
			tree.Reveal(new[] { children[10] });
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			// Collapsed all over, the root shows its show-more file row again
			tree.CollapseAll();
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(6, 0), branchSides.Of(tree).ToArray());

			tree.ShowAllFiles(tree.Root);
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());

			// Under a cap of one folder the root withholds D2, and its show-more row follows f9
			tree.SetFolderCap(1);
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(4, 7), branchSides.Of(tree).ToArray());

			tree.ShowAllFolders(tree.Root);
			AssertSidesKept();
			CollectionAssert.AreEqual(Sides(5, 6), branchSides.Of(tree).ToArray());
		}

		[TestMethod]
		public void Of_RecomputesWhenTheRootChildrenChange()
		{
			var tree = ThreeBranchTree();
			var branchSides = new MindMapBranchSides();
			CollectionAssert.AreEqual(new[] { false, true, true }, branchSides.Of(tree).ToArray());

			// The root lists a fourth child, g: both splits differ by one row, and the larger goes right
			tree.RefreshChildren(tree.Root, new[] { Folder(@"C:\Root\D1"), Folder(@"C:\Root\D2"), File(@"C:\Root\f.txt"), File(@"C:\Root\g.txt") });
			CollectionAssert.AreEqual(new[] { false, false, true, true }, branchSides.Of(tree).ToArray());

			// The same children in another order make another split: g, f and D2 against D1 with its two rows
			tree.RefreshChildren(tree.Root, new[] { File(@"C:\Root\g.txt"), File(@"C:\Root\f.txt"), Folder(@"C:\Root\D2"), Folder(@"C:\Root\D1") });
			CollectionAssert.AreEqual(new[] { false, false, false, true }, branchSides.Of(tree).ToArray());

			// A new tree is a new session
			var other = new MindMapTree(Folder(@"C:\Elsewhere"));
			tree.SetChildren(other.Root, new[] { File(@"C:\Elsewhere\x.txt"), File(@"C:\Elsewhere\y.txt") });
			CollectionAssert.AreEqual(new[] { false, true }, branchSides.Of(other).ToArray());
		}

		[TestMethod]
		public void Of_GivesTheShowMoreRowTheSideOfTheLastRealChildBeforeIt()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList());

			var sides = new MindMapBranchSides().Of(tree);

			// Eight folders and the row that shows the ninth: it takes the side of D8, the third one on the left
			var shown = tree.GetShownChildren(tree.Root);
			Assert.AreEqual(shown.Count, sides.Count);
			Assert.IsTrue(shown[^1].IsMoreFolders);
			Assert.AreEqual(sides[7], sides[^1]);
			CollectionAssert.AreEqual(Sides(5, 4), sides.ToArray());
		}

		[TestMethod]
		public void IsLeft_FollowsTheTopLevelBranch_AndIsFalseForTheRoot()
		{
			var tree = ThreeBranchTree();
			var children = tree.Root.Children!;
			var d1 = children[0];
			var d2 = children[1];

			// Until the sides are split, nothing is on the left
			var branchSides = new MindMapBranchSides();
			Assert.IsFalse(branchSides.IsLeft(d2.Children![0]));

			branchSides.Of(tree);

			// s1 hangs two levels below D1, which is on the right; b1 hangs below D2, which is on the left
			Assert.IsFalse(branchSides.IsLeft(d1.Children![0].Children![0]));
			Assert.IsFalse(branchSides.IsLeft(d1.Children[0]));
			Assert.IsFalse(branchSides.IsLeft(d1));
			Assert.IsTrue(branchSides.IsLeft(d2.Children[0]));
			Assert.IsTrue(branchSides.IsLeft(children[2]));

			// The root and a node that is not in the tree
			Assert.IsFalse(branchSides.IsLeft(tree.Root));
			Assert.IsFalse(branchSides.IsLeft(new MindMapNode(File(@"C:\x.txt"), 2, null)));
		}

		// Root → D1 (folder), D2 (folder), f1…f6 (files); D1 → a1…a8, D2 → b1. The folders are expanded
		private static MindMapTree TwoFoldersAndSixFiles(bool loaded)
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var items = new List<ListedItem> { Folder(@"C:\Root\D1"), Folder(@"C:\Root\D2") };
			items.AddRange(Enumerable.Range(1, 6).Select(i => File($@"C:\Root\f{i}.txt")));
			tree.SetChildren(tree.Root, items);

			if (loaded)
			{
				tree.SetChildren(tree.Root.Children![0], Enumerable.Range(1, 8).Select(i => File($@"C:\Root\D1\a{i}.txt")).ToList(), expand: true);
				tree.SetChildren(tree.Root.Children[1], new[] { File(@"C:\Root\D2\b1.txt") }, expand: true);
			}

			return tree;
		}

		[TestMethod]
		public void Rebalance_SplitsAgainByTheRowsTheBranchesTakeUpNow()
		{
			// A session lists the root before any level below it is loaded: every branch weighs one row
			var tree = TwoFoldersAndSixFiles(loaded: false);
			var children = tree.Root.Children!;
			var branchSides = new MindMapBranchSides();
			CollectionAssert.AreEqual(Sides(4, 4), branchSides.Of(tree).ToArray());

			// D1 takes eight rows now and everything else one, but the root holds the same children
			tree.SetChildren(children[0], Enumerable.Range(1, 8).Select(i => File($@"C:\Root\D1\a{i}.txt")).ToList(), expand: true);
			tree.SetChildren(children[1], new[] { File(@"C:\Root\D2\b1.txt") }, expand: true);
			CollectionAssert.AreEqual(Sides(4, 4), branchSides.Of(tree).ToArray());

			// D1 alone on the right balances the other seven branches
			branchSides.Rebalance(tree);
			CollectionAssert.AreEqual(Sides(1, 7), branchSides.Of(tree).ToArray());
			Assert.IsFalse(branchSides.IsLeft(children[0]));
			Assert.IsTrue(branchSides.IsLeft(children[7]));

			// From there on the sides stay where the rebalance put them
			tree.Toggle(children[0]);
			CollectionAssert.AreEqual(Sides(1, 7), branchSides.Of(tree).ToArray());
		}

		[TestMethod]
		public void Rebalance_BeforeAnySplit_TakesThePlaceOfTheFirstOne()
		{
			// The levels are in before the sides are ever asked for
			var tree = TwoFoldersAndSixFiles(loaded: true);
			var children = tree.Root.Children!;
			var branchSides = new MindMapBranchSides();

			branchSides.Rebalance(tree);
			Assert.IsFalse(branchSides.IsLeft(children[0]));
			Assert.IsTrue(branchSides.IsLeft(children[1]));

			// Collapsed before the first split made afterwards, D1 would weigh a single row and the
			// eight branches would be split four against four
			tree.Toggle(children[0]);
			CollectionAssert.AreEqual(Sides(1, 7), branchSides.Of(tree).ToArray());
		}
	}
}
