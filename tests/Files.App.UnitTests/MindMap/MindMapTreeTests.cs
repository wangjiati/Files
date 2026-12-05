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
	public sealed class MindMapTreeTests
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

		[TestMethod]
		public void Visible_IsPreOrder_WithRootFirst()
		{
			var tree = ThreeLevelTree();
			CollectionAssert.AreEqual(new[] { "Root", "A", "a1", "a2", "b" }, tree.Visible.Select(n => n.Name).ToArray());
			CollectionAssert.AreEqual(new[] { 1, 2, 3, 3, 2 }, tree.Visible.Select(n => n.Level).ToArray());
			Assert.AreEqual(0, tree.Root.Index);
			Assert.IsTrue(tree.Root.Children![1].IsVisible);

			// Looked up by item: the container callback, double-click and keyboard all rely on it
			var a1 = tree.Root.Children[0].Children![0];
			Assert.AreSame(a1, tree.Find(a1.Item));
			Assert.IsNull(tree.Find(File(@"C:\Elsewhere\x.txt")));
		}

		[TestMethod]
		public void FileCap_ShowsEightFilesAndCountsTheRest()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			// Folders and files interleaved: every folder is shown, only the first 8 files are
			var items = new List<ListedItem> { Folder(@"C:\Root\Sub") };
			for (var i = 1; i <= 9; i++)
			{
				items.Add(File($@"C:\Root\f{i}.txt"));
				if (i == 4) items.Add(Folder(@"C:\Root\Zeta"));
			}
			tree.SetChildren(tree.Root, items);

			Assert.AreEqual(10, tree.GetShownChildren(tree.Root).Count);   // 2 folders + 8 files
			Assert.AreEqual(1, tree.Root.HiddenFileCount);
			Assert.IsFalse(tree.GetShownChildren(tree.Root).Any(n => n.Name == "f9.txt"));
			Assert.IsTrue(tree.GetShownChildren(tree.Root).Any(n => n.Name == "Zeta"));
		}

		[TestMethod]
		public void FileCap_ExactlyEightFiles_HidesNothing()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 8).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			Assert.AreEqual(0, tree.Root.HiddenFileCount);
			Assert.AreEqual(8, tree.GetShownChildren(tree.Root).Count);
		}

		[TestMethod]
		public void ShowAllFiles_ExposesWithheldFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			tree.ShowAllFiles(tree.Root);
			Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count);
			Assert.AreEqual(0, tree.Root.HiddenFileCount);
		}

		[TestMethod]
		public void Toggle_OnCollapsedFolderWithWithheldFiles_ShowsAllFiles()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			tree.Toggle(tree.Root);
			Assert.IsFalse(tree.Root.IsExpanded);
			tree.Toggle(tree.Root);
			Assert.IsTrue(tree.Root.IsExpanded);
			Assert.IsTrue(tree.Root.ShowAllFiles);
			Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count);
		}

		[TestMethod]
		public void NodesAtLevelSixteen_NeverExpand()
		{
			var tree = new MindMapTree(Folder(@"C:\L1"));
			var node = tree.Root;
			for (var level = 2; level <= MindMapTree.MaxLevel; level++)
			{
				tree.SetChildren(node, [Folder($@"C:\L{level}")]);
				node = node.Children![0];
			}

			Assert.AreEqual(MindMapTree.MaxLevel, node.Level);
			Assert.IsFalse(node.CanExpand);
			Assert.IsFalse(node.IsExpandable);

			// Even when a child is forced onto level 17, level 16 does not expand
			tree.SetChildren(node, [Folder(@"C:\L17")]);
			tree.ExpandAfterLoad(node);
			Assert.IsFalse(node.IsExpanded);
			Assert.IsFalse(tree.Toggle(node));
			Assert.IsFalse(node.IsExpandable);
			Assert.IsEmpty(tree.GetFoldersToLoad(MindMapTree.MaxLevel));
		}

		[TestMethod]
		public void ExpandLoadedFolders_ExpandsFolderWithChildren_ButNotALoadedEmptyOne()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\HasKids"), Folder(@"C:\Root\Empty")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\HasKids\f.txt")]);
			tree.SetChildren(tree.Root.Children[1], []);
			tree.ExpandLoadedFolders(2);
			Assert.IsTrue(tree.Root.Children[0].IsExpanded);
			Assert.IsFalse(tree.Root.Children[1].IsExpanded);
			CollectionAssert.AreEqual(new[] { "Root", "HasKids", "f.txt", "Empty" }, tree.Visible.Select(n => n.Name).ToArray());

			// ExpandAfterLoad itself opens a loaded folder only once it has children
			var empty = tree.Root.Children[1];
			tree.ExpandAfterLoad(empty);
			Assert.IsFalse(empty.IsExpanded);
			tree.SetChildren(empty, [File(@"C:\Root\Empty\late.txt")]);
			tree.ExpandAfterLoad(empty);
			Assert.IsTrue(empty.IsExpanded);
		}

		[TestMethod]
		public void GetFoldersToLoad_SkipsUnsuitableFolders_AndCapsAtTwoHundred()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var items = new List<ListedItem>
			{
				Folder(@"C:\Root\Junction", FileAttributes.Directory | FileAttributes.ReparsePoint),
				new ShortcutItem { ItemPath = @"C:\Root\link", ItemNameRaw = "link", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },
				new GitShortcutItem { ItemPath = @"C:\Root\gitlink", ItemNameRaw = "gitlink", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },
			};
			for (var i = 3; i <= 206; i++)
				items.Add(Folder($@"C:\Root\D{i:D3}"));
			tree.SetChildren(tree.Root, items);

			var toLoad = tree.GetFoldersToLoad(2);
			Assert.AreEqual(MindMapTree.MaxAutoLoadPerLevel, toLoad.Count);
			Assert.AreEqual("D003", toLoad[0].Name);
			Assert.AreEqual("D202", toLoad[^1].Name);
			Assert.IsFalse(toLoad.Any(n => !n.IsRealDirectory));
			Assert.IsFalse(toLoad.Any(n => n.Name == "gitlink"));
		}

		[TestMethod]
		public void BeginLoad_MarksFolderLoading_SoItIsNotLoadedTwice()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), Folder(@"C:\Root\B")]);
			var a = tree.Root.Children![0];

			tree.BeginLoad(a);
			Assert.IsTrue(a.IsLoading);
			CollectionAssert.AreEqual(new[] { "B" }, tree.GetFoldersToLoad(2).Select(n => n.Name).ToArray());

			tree.SetChildren(a, []);
			Assert.IsFalse(a.IsLoading);
		}

		[TestMethod]
		public void CollapseAll_KeepsOnlyRootExpanded_AndClearsShowAllFiles()
		{
			var tree = ThreeLevelTree();
			tree.Root.ShowAllFiles = true;
			tree.CollapseAll();
			Assert.IsTrue(tree.Root.IsExpanded);
			Assert.IsFalse(tree.Root.Children![0].IsExpanded);
			Assert.IsFalse(tree.Root.ShowAllFiles);
			CollectionAssert.AreEqual(new[] { "Root", "A", "b" }, tree.Visible.Select(n => n.Name).ToArray());
		}

		[TestMethod]
		public void FindAll_IsCaseInsensitiveSubstring_OverLoadedNodesIncludingCollapsed()
		{
			var tree = ThreeLevelTree();
			tree.CollapseAll();
			CollectionAssert.AreEqual(new[] { "a2" }, tree.FindAll("  A2 ").Select(n => n.Name).ToArray());
			CollectionAssert.AreEqual(new[] { "A", "a1", "a2" }, tree.FindAll("a").Select(n => n.Name).ToArray());
			Assert.IsEmpty(tree.FindAll("   "));
			Assert.IsEmpty(tree.FindAll(null));
		}

		[TestMethod]
		public void Reveal_ExpandsCollapsedAncestors_AndReportsWhetherAnythingChanged()
		{
			var tree = ThreeLevelTree();
			tree.CollapseAll();
			var a1 = tree.Root.Children![0].Children![0];
			Assert.IsTrue(tree.Reveal([a1]));
			Assert.IsTrue(a1.IsVisible);
			Assert.IsFalse(tree.Reveal([a1]));
		}

		[TestMethod]
		public void Reveal_LiftsTheFileCap_WhenAHitIsWithheld()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			var f9 = tree.Root.Children![8];
			Assert.IsFalse(f9.IsVisible);

			Assert.IsTrue(tree.Reveal([f9]));
			Assert.IsTrue(tree.Root.ShowAllFiles);
			Assert.IsTrue(f9.IsVisible);
			Assert.IsFalse(tree.Reveal([f9]));

			// A hit within the cap has nothing withheld to lift
			var shown = new MindMapTree(Folder(@"C:\Root"));
			shown.SetChildren(shown.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			Assert.IsFalse(shown.Reveal([shown.Root.Children![0]]));
			Assert.IsFalse(shown.Root.ShowAllFiles);
		}

		[TestMethod]
		public void GetBranchIndex_FollowsTheTopLevelBranch_AndRootIsZero()
		{
			var tree = ThreeLevelTree();
			Assert.AreEqual(0, tree.GetBranchIndex(tree.Root));
			Assert.AreEqual(0, tree.GetBranchIndex(tree.Root.Children![0].Children![1]));
			Assert.AreEqual(1, tree.GetBranchIndex(tree.Root.Children[1]));
		}

		[TestMethod]
		public void IsExpandable_FalseForFilesAndEmptyFolders()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\Empty"), File(@"C:\Root\f.txt")]);
			tree.SetChildren(tree.Root.Children![0], []);
			Assert.IsFalse(tree.Root.Children![0].IsExpandable);
			Assert.IsFalse(tree.Root.Children[1].IsExpandable);
			Assert.IsTrue(tree.Root.IsExpandable);
		}

		[TestMethod]
		public void CollapseDeeperThan_CollapsesLoadedFoldersAtOrBelowTheDepth()
		{
			var tree = ThreeLevelTree();
			Assert.IsTrue(tree.CollapseDeeperThan(2));
			CollectionAssert.AreEqual(new[] { "Root", "A", "b" }, tree.Visible.Select(n => n.Name).ToArray());
			Assert.IsFalse(tree.CollapseDeeperThan(2));
			Assert.IsTrue(tree.Root.IsExpanded);

			// Display depth set to 1: only the root is left
			Assert.IsTrue(tree.CollapseDeeperThan(1));
			CollectionAssert.AreEqual(new[] { "Root" }, tree.Visible.Select(n => n.Name).ToArray());
			Assert.IsFalse(tree.Root.IsExpanded);
		}
	}
}
