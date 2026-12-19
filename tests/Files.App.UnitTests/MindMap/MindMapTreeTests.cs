// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Enums;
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

		// A folder that is a link to another place, the way the enumerator lists one
		private static ListedItem LinkFolder(string path, LinkKind kind) => new LinkItem(kind)
		{
			ItemPath = path,
			ItemNameRaw = Path.GetFileName(path),
			PrimaryItemAttribute = StorageItemTypes.Folder,
			ItemType = "Folder",
			ItemFileAttributes = FileAttributes.Directory | FileAttributes.ReparsePoint,
		};

		// Root → A (folder), b (file); A → a1 (file), Sub (folder); Sub → s1 (file)
		private static MindMapTree TreeToRefresh()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), Folder(@"C:\Root\A\Sub")]);
			tree.SetChildren(tree.Root.Children[0].Children![1], [File(@"C:\Root\A\Sub\s1")]);
			return tree;
		}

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

			var shown = tree.GetShownChildren(tree.Root);
			Assert.AreEqual(11, shown.Count);   // 2 folders + 8 files + the show-more row
			Assert.AreEqual(1, tree.Root.HiddenFileCount);
			Assert.IsFalse(shown.Any(n => n.Name == "f9.txt"));
			Assert.IsTrue(shown.Any(n => n.Name == "Zeta"));
			Assert.IsTrue(shown[^1].IsMoreFiles);
			Assert.AreSame(tree.Root, shown[^1].Parent);
			Assert.IsTrue(tree.Visible.Contains(shown[^1]));
			Assert.AreEqual(tree.Visible.Count - 1, shown[^1].Index);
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
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFiles));
		}

		[TestMethod]
		public void Toggle_OnExpandedFolderWithWithheldFiles_KeepsTheCapAndShowMoreRow()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			tree.Toggle(tree.Root);
			Assert.IsFalse(tree.Root.IsExpanded);
			Assert.IsEmpty(tree.GetShownChildren(tree.Root));
			tree.Toggle(tree.Root);
			Assert.IsTrue(tree.Root.IsExpanded);
			Assert.IsFalse(tree.Root.ShowAllFiles);
			Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count); // 8 files + the show-more row
			Assert.IsTrue(tree.GetShownChildren(tree.Root)[^1].IsMoreFiles);
		}

		[TestMethod]
		public void SetFileCap_UpdatesTheRowsAndTheShowMoreCount()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"), 2);
			tree.SetChildren(tree.Root, Enumerable.Range(1, 6).Select(i => File($@"C:\Root\f{i}.txt")).ToList());

			Assert.AreEqual(3, tree.GetShownChildren(tree.Root).Count); // 2 files + the show-more row
			Assert.AreEqual(4, tree.Root.HiddenFileCount);

			tree.SetFileCap(4);
			Assert.AreEqual(5, tree.GetShownChildren(tree.Root).Count); // 4 files + the show-more row
			Assert.AreEqual(2, tree.Root.HiddenFileCount);

			tree.SetFileCap(0);
			Assert.AreEqual(6, tree.GetShownChildren(tree.Root).Count);
			Assert.AreEqual(0, tree.Root.HiddenFileCount);
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFiles));
		}

		[TestMethod]
		public void FolderCap_ShowsEightFoldersAndCountsTheRest()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var items = Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList();
			tree.SetChildren(tree.Root, items);

			var shown = tree.GetShownChildren(tree.Root);
			Assert.AreEqual(9, shown.Count); // 8 folders + the show-more row
			Assert.AreEqual(1, tree.Root.HiddenFolderCount);
			Assert.IsFalse(shown.Any(n => n.Name == "D9"));
			Assert.IsTrue(shown[^1].IsMoreFolders);
			Assert.IsFalse(shown[^1].IsMoreFiles);
			Assert.AreSame(tree.Root, shown[^1].Parent);
			Assert.IsTrue(tree.Visible.Contains(shown[^1]));
		}

		[TestMethod]
		public void FolderCap_InterleavesWithTheFileCapAndKeepsBothShowMoreRows()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"), fileCap: 2, folderCap: 2);
			var items = new List<ListedItem>();
			for (var i = 1; i <= 4; i++)
			{
				items.Add(Folder($@"C:\Root\D{i}"));
				items.Add(File($@"C:\Root\f{i}.txt"));
			}
			tree.SetChildren(tree.Root, items);

			var shown = tree.GetShownChildren(tree.Root);
			Assert.AreEqual(6, shown.Count); // D1, f1, D2, f2, more folders, more files
			CollectionAssert.AreEqual(new[] { "D1", "f1.txt", "D2", "f2.txt" }, shown.Take(4).Select(n => n.Name).ToArray());
			Assert.IsTrue(shown[4].IsMoreFolders);
			Assert.IsTrue(shown[5].IsMoreFiles);
			Assert.AreEqual(2, tree.Root.HiddenFolderCount);
			Assert.AreEqual(2, tree.Root.HiddenFileCount);
		}

		[TestMethod]
		public void SetFolderCap_UpdatesTheRowsAndTheShowMoreCount()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"), folderCap: 2);
			tree.SetChildren(tree.Root, Enumerable.Range(1, 6).Select(i => Folder($@"C:\Root\D{i}")).ToList());

			Assert.AreEqual(3, tree.GetShownChildren(tree.Root).Count); // 2 folders + the show-more row
			Assert.AreEqual(4, tree.Root.HiddenFolderCount);

			tree.SetFolderCap(4);
			Assert.AreEqual(5, tree.GetShownChildren(tree.Root).Count); // 4 folders + the show-more row
			Assert.AreEqual(2, tree.Root.HiddenFolderCount);

			tree.SetFolderCap(0);
			Assert.AreEqual(6, tree.GetShownChildren(tree.Root).Count);
			Assert.AreEqual(0, tree.Root.HiddenFolderCount);
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFolders));
		}

		[TestMethod]
		public void ShowAllFolders_ExposesWithheldFolders()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList());
			tree.ShowAllFolders(tree.Root);

			Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count);
			Assert.AreEqual(0, tree.Root.HiddenFolderCount);
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFolders));
		}

		[TestMethod]
		public void FirstNewlyShownChild_IsTheOneAfterTheCap()
		{
			// Nine folders and two files, interleaved
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var items = new List<ListedItem>();
			for (var i = 1; i <= 9; i++)
			{
				items.Add(Folder($@"C:\Root\D{i}"));
				if (i <= 2)
					items.Add(File($@"C:\Root\f{i}.txt"));
			}
			tree.SetChildren(tree.Root, items);

			// The ninth folder is the first one the show-more row of the root withholds
			var ninth = tree.FirstNewlyShownChild(tree.Root, folders: true);
			Assert.AreEqual("D9", ninth?.Name);
			Assert.IsFalse(ninth!.IsVisible);

			tree.ShowAllFolders(tree.Root);
			Assert.IsTrue(ninth.IsVisible);

			// Two files never reach past the cap of eight: no row withholds one, and none is the first withheld
			Assert.IsNull(tree.FirstNewlyShownChild(tree.Root, folders: false));

			// A smaller cap counts the files alone, in the order of the folder's children
			var small = new MindMapTree(Folder(@"C:\Root"), fileCap: 2);
			small.SetChildren(small.Root, new[] { Folder(@"C:\Root\A"), File(@"C:\Root\b"), Folder(@"C:\Root\C"), File(@"C:\Root\d"), File(@"C:\Root\e") });
			Assert.AreEqual("e", small.FirstNewlyShownChild(small.Root, folders: false)?.Name);
			Assert.IsNull(small.FirstNewlyShownChild(small.Root, folders: true));

			// A folder that is not loaded holds no children to count
			var fresh = new MindMapTree(Folder(@"C:\Root"));
			Assert.IsNull(fresh.FirstNewlyShownChild(fresh.Root, folders: true));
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
			var tree = new MindMapTree(Folder(@"C:\Root"), folderCap: 0);
			var items = new List<ListedItem>
			{
				LinkFolder(@"C:\Root\Junction", LinkKind.Junction),
				LinkFolder(@"C:\Root\SymbolicLink", LinkKind.SymbolicLink),
				LinkFolder(@"C:\Root\Mounted", LinkKind.VolumeMountPoint),
				new ShortcutItem { ItemPath = @"C:\Root\link", ItemNameRaw = "link", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },
				new GitShortcutItem { ItemPath = @"C:\Root\gitlink", ItemNameRaw = "gitlink", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },

				// A synced or a project folder carries the reparse attribute without leading anywhere else:
				// it is loaded like any other folder
				Folder(@"C:\Root\Synced", FileAttributes.Directory | FileAttributes.ReparsePoint),
			};
			for (var i = 3; i <= 206; i++)
				items.Add(Folder($@"C:\Root\D{i:D3}"));
			tree.SetChildren(tree.Root, items);

			var toLoad = tree.GetFoldersToLoad(2);
			Assert.AreEqual(MindMapTree.MaxAutoLoadPerLevel, toLoad.Count);
			Assert.AreEqual("Synced", toLoad[0].Name);
			Assert.AreEqual("D003", toLoad[1].Name);
			Assert.AreEqual("D201", toLoad[^1].Name);
			Assert.IsTrue(toLoad.All(n => n.IsRealDirectory));
			Assert.IsFalse(toLoad.Any(n => n.Name is "Junction" or "SymbolicLink" or "Mounted" or "link" or "gitlink"));

			// What keeps the last ones out is the cap, not the folder
			Assert.IsTrue(tree.Root.Children!.First(n => n.Name == "D202").IsRealDirectory);
		}

		[TestMethod]
		public void IsRealDirectory_ExcludesShortcutsAndLinksToAnotherPlace_ButNotAFolderThatOnlyCarriesTheReparseAttribute()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root,
			[
				Folder(@"C:\Root\Plain"),
				Folder(@"C:\Root\Synced", FileAttributes.Directory | FileAttributes.ReparsePoint),
				LinkFolder(@"C:\Root\Junction", LinkKind.Junction),
				LinkFolder(@"C:\Root\SymbolicLink", LinkKind.SymbolicLink),
				LinkFolder(@"C:\Root\Mounted", LinkKind.VolumeMountPoint),
				new ShortcutItem { ItemPath = @"C:\Root\link", ItemNameRaw = "link", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },
				File(@"C:\Root\f.txt"),
			]);

			var children = tree.Root.Children!;

			Assert.IsTrue(children[0].IsRealDirectory);
			Assert.IsTrue(children[1].IsRealDirectory);
			Assert.IsFalse(children[2].IsRealDirectory);
			Assert.IsFalse(children[3].IsRealDirectory);
			Assert.IsFalse(children[4].IsRealDirectory);
			Assert.IsFalse(children[5].IsRealDirectory);
			Assert.IsFalse(children[6].IsRealDirectory);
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
		public void CollapseAll_KeepsOnlyRootExpanded_AndClearsShowAllCaps()
		{
			var tree = ThreeLevelTree();
			tree.Root.ShowAllFiles = true;
			tree.Root.ShowAllFolders = true;
			tree.CollapseAll();
			Assert.IsTrue(tree.Root.IsExpanded);
			Assert.IsFalse(tree.Root.Children![0].IsExpanded);
			Assert.IsFalse(tree.Root.ShowAllFiles);
			Assert.IsFalse(tree.Root.ShowAllFolders);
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
		public void FindAll_AlsoReturnsWhatTheExtraMatchSays()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b.txt")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1.txt"), File(@"C:\Root\A\a2.txt")]);

			// The name of b.txt holds nothing of the query: the extra match alone takes it
			CollectionAssert.AreEqual(
				new[] { "A", "a1.txt", "a2.txt", "b.txt" },
				tree.FindAll("a", node => node.Name == "b.txt").Select(n => n.Name).ToArray());

			// Without a query there is nothing to search, whatever the extra match says
			Assert.IsEmpty(tree.FindAll("   ", node => true));
		}

		[TestMethod]
		public void FindAll_WithoutAnExtraMatch_MatchesTheNameOnly()
		{
			var tree = ThreeLevelTree();
			tree.CollapseAll();
			tree.Root.Children![1].Item.TranslatedName = "a translation";
			tree.Root.Children[0].Children![1].Item.AiSummary = "a summary";

			CollectionAssert.AreEqual(new[] { "a2" }, tree.FindAll("  A2 ").Select(n => n.Name).ToArray());
			CollectionAssert.AreEqual(new[] { "A", "a1", "a2" }, tree.FindAll("a").Select(n => n.Name).ToArray());
			CollectionAssert.AreEqual(new[] { "A", "a1", "a2" }, tree.FindAll("a", null).Select(n => n.Name).ToArray());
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
			Assert.IsTrue(tree.Visible.Any(n => n.IsMoreFiles));

			Assert.IsTrue(tree.Reveal([f9]));
			Assert.IsTrue(tree.Root.ShowAllFiles);
			Assert.IsTrue(f9.IsVisible);
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFiles));
			Assert.IsFalse(tree.Reveal([f9]));

			// A hit within the cap has nothing withheld to lift
			var shown = new MindMapTree(Folder(@"C:\Root"));
			shown.SetChildren(shown.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			Assert.IsFalse(shown.Reveal([shown.Root.Children![0]]));
			Assert.IsFalse(shown.Root.ShowAllFiles);
		}

		[TestMethod]
		public void Reveal_LiftsTheFolderCap_WhenAFolderHitIsWithheld()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList());
			var d9 = tree.Root.Children![8];
			Assert.IsFalse(d9.IsVisible);
			Assert.IsTrue(tree.Visible.Any(n => n.IsMoreFolders));

			Assert.IsTrue(tree.Reveal([d9]));
			Assert.IsTrue(tree.Root.ShowAllFolders);
			Assert.IsTrue(d9.IsVisible);
			Assert.IsFalse(tree.Visible.Any(n => n.IsMoreFolders));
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
		public void RefreshChildren_KeepsTheNodesOfChildrenThatStay_WithWhatTheyLoadedAndWhetherTheyAreOpen()
		{
			var tree = TreeToRefresh();
			var a = tree.Root.Children![0];
			var a1 = a.Children![0];
			var sub = a.Children[1];
			var s1 = sub.Children![0];
			var subBefore = sub.Item;
			tree.ExpandLoadedFolders(2);
			tree.ExpandAfterLoad(sub);
			tree.ShowAllFiles(sub);

			// A new listing: the children there before as new instances, one of them spelled the other
			// way round, and one more
			var a1Listed = File(@"C:\Root\A\a1");
			var subListed = Folder(@"C:\ROOT\a\SUB");
			var a2 = File(@"C:\Root\A\a2");

			Assert.IsTrue(tree.RefreshChildren(a, [a1Listed, subListed, a2]));

			// The nodes stay and hold the items of the listing now
			Assert.AreSame(a1, a.Children![0]);
			Assert.AreSame(sub, a.Children[1]);
			Assert.AreSame(a, a1.Parent);
			Assert.AreSame(a1Listed, a1.Item);
			Assert.AreSame(subListed, sub.Item);
			Assert.AreEqual("SUB", sub.Name);
			Assert.AreEqual(3, a.Children[2].Level);
			Assert.AreEqual(1, a.FolderCount);
			Assert.AreEqual(2, a.FileCount);

			// What a node had loaded stayed with it
			Assert.IsTrue(sub.IsLoaded);
			Assert.IsTrue(sub.IsExpanded);
			Assert.IsTrue(sub.ShowAllFiles);
			Assert.AreSame(s1, sub.Children![0]);
			CollectionAssert.AreEqual(new[] { "Root", "A", "a1", "SUB", "s1", "a2", "b" }, tree.Visible.Select(n => n.Name).ToArray());

			// The tree knows a child by the item of the listing, not by the one before
			Assert.AreSame(sub, tree.Find(subListed));
			Assert.IsNull(tree.Find(subBefore));
		}

		[TestMethod]
		public void RefreshChildren_AddsNewPaths_DropsGoneOnes_AndFollowsTheOrderOfTheListing()
		{
			var tree = TreeToRefresh();
			var a = tree.Root.Children![0];
			var a1 = a.Children![0];
			var sub = a.Children[1];
			var fresh = Folder(@"C:\Root\A\Fresh");

			// a1 is gone, a folder that was not there is, and Sub comes first now
			Assert.IsTrue(tree.RefreshChildren(a, [sub.Item, fresh]));

			CollectionAssert.AreEqual(new[] { "Sub", "Fresh" }, a.Children!.Select(n => n.Name).ToArray());

			// The child that is gone is dropped with its node. The new one gets a node that nothing has loaded
			Assert.IsNull(tree.Find(a1.Item));
			Assert.AreSame(sub, a.Children[0]);
			Assert.IsTrue(sub.IsLoaded);
			Assert.IsFalse(a.Children[1].IsLoaded);
			Assert.IsNull(a.Children[1].Children);
			Assert.AreEqual(2, a.FolderCount);
			Assert.AreEqual(0, a.FileCount);
		}

		[TestMethod]
		public void RefreshChildren_WithTheSameListingAgain_ChangesNothing_AndReturnsFalse()
		{
			var tree = TreeToRefresh();
			var a = tree.Root.Children![0];
			var before = a.Children!;
			var listed = before.Select(node => node.IsFolder ? Folder(node.Path) : File(node.Path)).ToList();

			// The rows still show the items the nodes hold, so the nodes go on holding them
			Assert.IsFalse(tree.RefreshChildren(a, listed));

			Assert.AreSame(before, a.Children);
			Assert.AreSame(before[0].Item, a.Children![0].Item);
			Assert.IsNull(tree.Find(listed[0]));
			Assert.AreEqual(1, a.FolderCount);
			Assert.AreEqual(1, a.FileCount);
			CollectionAssert.AreEqual(new[] { "Root", "A", "b" }, tree.Visible.Select(n => n.Name).ToArray());
		}

		[TestMethod]
		public void RefreshChildren_OnAFolderThatIsNotLoaded_LeavesItToTheLoad()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\Unloaded"), Folder(@"C:\Root\Loading")]);
			var unloaded = tree.Root.Children![0];
			var loading = tree.Root.Children[1];
			tree.BeginLoad(loading);

			// Listing a folder again is not loading it
			Assert.IsFalse(tree.RefreshChildren(unloaded, [File(@"C:\Root\Unloaded\f.txt")]));
			Assert.IsFalse(tree.RefreshChildren(loading, [File(@"C:\Root\Loading\f.txt")]));

			Assert.IsNull(unloaded.Children);
			Assert.IsFalse(unloaded.IsLoaded);
			Assert.IsNull(loading.Children);
			Assert.IsTrue(loading.IsLoading);
			Assert.IsFalse(loading.IsLoaded);
			CollectionAssert.AreEqual(new[] { "Unloaded" }, tree.GetFoldersToLoad(2).Select(n => n.Name).ToArray());
		}

		[TestMethod]
		public void RefreshChildren_MatchesByPath_SoAChildWithoutOneIsNotFoundAgain()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			var nameless = Folder(@"C:\Root\Temp");
			nameless.ItemPath = string.Empty;
			tree.SetChildren(tree.Root, [nameless]);
			var node = tree.Root.Children![0];
			var listed = Folder(@"C:\Root\Temp");
			listed.ItemPath = string.Empty;

			// The root is a folder like any other
			Assert.IsTrue(tree.RefreshChildren(tree.Root, [listed]));

			Assert.AreNotSame(node, tree.Root.Children!.Single());
			Assert.AreSame(listed, tree.Root.Children.Single().Item);
		}

		[TestMethod]
		public void FindFolder_FindsLoadedFoldersByPath_WithoutRegardToCase()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\Unloaded"), Folder(@"C:\Root\A"), File(@"C:\Root\b.txt")]);
			tree.SetChildren(tree.Root.Children![1], [Folder(@"C:\Root\A\Sub"), File(@"C:\Root\A\a1.txt")]);
			var a = tree.Root.Children[1];
			var sub = a.Children![0];
			tree.SetChildren(sub, [File(@"C:\Root\A\Sub\s1")]);

			// Loaded folders are found, the root included, however deep and whether open or not
			tree.CollapseAll();
			Assert.AreSame(tree.Root, tree.FindFolder(@"c:\ROOT"));
			Assert.AreSame(a, tree.FindFolder(@"C:\Root\A"));
			Assert.AreSame(sub, tree.FindFolder(@"c:\root\a\SUB"));

			// A folder that is not loaded, a file and a path the tree does not hold are no folder of the tree
			Assert.IsNull(tree.FindFolder(@"C:\Root\Unloaded"));
			Assert.IsNull(tree.FindFolder(@"C:\Root\A\a1.txt"));
			Assert.IsNull(tree.FindFolder(@"C:\Root\Nowhere"));
			Assert.IsNull(tree.FindFolder(string.Empty));
			Assert.IsNull(tree.FindFolder(null!));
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
