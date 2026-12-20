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
	public sealed class MindMapNavigationTests
	{
		private static ListedItem Folder(string path) => new(null)
		{
			ItemPath = path,
			ItemNameRaw = Path.GetFileName(path),
			PrimaryItemAttribute = StorageItemTypes.Folder,
			ItemType = "Folder",
			ItemFileAttributes = FileAttributes.Directory,
		};

		private static ListedItem File(string path) => new(null)
		{
			ItemPath = path,
			ItemNameRaw = Path.GetFileName(path),
			PrimaryItemAttribute = StorageItemTypes.File,
			ItemType = "File",
		};

		// Root -> A (folder), b (file); A -> a1, a2
		private static MindMapTree ThreeLevelTree()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b")]);
			tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2")]);
			tree.ExpandLoadedFolders(2);
			return tree;
		}

		[TestMethod]
		public void Move_UpAndDown_StepThroughVisibleNodes()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, a, MindMapDirection.Up));
			Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Down));
			Assert.AreSame(a.Children[1], MindMapNavigation.Move(tree, a.Children[0], MindMapDirection.Down));
			Assert.IsNull(MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Up));
			Assert.IsNull(MindMapNavigation.Move(tree, tree.Root.Children[1], MindMapDirection.Down));
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, tree.Root.Children[1], MindMapDirection.Home));
			Assert.AreSame(tree.Root.Children[1], MindMapNavigation.Move(tree, tree.Root, MindMapDirection.End));
		}

		[TestMethod]
		public void Move_Right_GoesToTheFirstChildOfAnExpandedFolder_OrRequestsExpand()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			Assert.AreSame(a, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Right));
			Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Right));
			Assert.IsNull(MindMapNavigation.Move(tree, a.Children[0], MindMapDirection.Right));   // A file has no children

			tree.CollapseAll();
			Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Right));                 // Collapsed: expand in place
			var fresh = new MindMapTree(Folder(@"C:\Root"));
			fresh.SetChildren(fresh.Root, [Folder(@"C:\Root\New")]);
			Assert.IsNull(MindMapNavigation.Move(fresh, fresh.Root.Children![0], MindMapDirection.Right));   // Not loaded: the same
		}

		[TestMethod]
		public void Move_StopsOnTheShowMoreRows()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			var f8 = tree.Root.Children![7];
			var more = tree.Visible.Single(n => n.IsMoreFiles);
			Assert.AreEqual(f8.Index + 1, more.Index);

			Assert.AreSame(f8, MindMapNavigation.Move(tree, tree.Root.Children[6], MindMapDirection.Down));
			Assert.AreSame(more, MindMapNavigation.Move(tree, f8, MindMapDirection.Down));
			Assert.IsNull(MindMapNavigation.Move(tree, more, MindMapDirection.Down));
			Assert.AreSame(more, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.End));

			// The row is drawn like any other node: Up and Home step back through the map from it
			Assert.AreSame(f8, MindMapNavigation.Move(tree, more, MindMapDirection.Up));
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, more, MindMapDirection.Home));

			// The row is no folder: no key is a way in, and the way back leads to the folder that withholds the items
			Assert.IsNull(MindMapNavigation.Move(tree, more, MindMapDirection.Right));
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, more, MindMapDirection.Left));

			var folders = new MindMapTree(Folder(@"C:\Root"));
			folders.SetChildren(folders.Root, Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList());
			var d8 = folders.Root.Children![7];
			var moreFolders = folders.Visible.Single(n => n.IsMoreFolders);
			Assert.AreEqual(d8.Index + 1, moreFolders.Index);

			Assert.AreSame(d8, MindMapNavigation.Move(folders, folders.Root.Children[6], MindMapDirection.Down));
			Assert.AreSame(moreFolders, MindMapNavigation.Move(folders, d8, MindMapDirection.Down));
			Assert.IsNull(MindMapNavigation.Move(folders, moreFolders, MindMapDirection.Down));
			Assert.AreSame(moreFolders, MindMapNavigation.Move(folders, folders.Root, MindMapDirection.End));
			Assert.IsNull(MindMapNavigation.Move(folders, moreFolders, MindMapDirection.Right));
			Assert.AreSame(folders.Root, MindMapNavigation.Move(folders, moreFolders, MindMapDirection.Left));
		}

		[TestMethod]
		public void Move_End_LandsOnTheLastVisibleNodeEvenIfItIsAShowMoreRow()
		{
			// Root → A (folder), Z (folder); A → a1, a2; Z → nine files
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, new[] { Folder(@"C:\Root\A"), Folder(@"C:\Root\Z") });
			tree.SetChildren(tree.Root.Children![0], new[] { File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2") });
			tree.SetChildren(tree.Root.Children[1], Enumerable.Range(1, 9).Select(i => File($@"C:\Root\Z\z{i}.txt")).ToList());
			tree.ExpandLoadedFolders(2);

			// The last row the map draws is the one that shows the files Z withholds
			var more = tree.Visible[^1];
			Assert.IsTrue(more.IsMoreFiles);
			Assert.AreSame(more, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.End));
			Assert.AreSame(more, MindMapNavigation.Move(tree, tree.Root.Children[0].Children![0], MindMapDirection.End));
			Assert.AreSame(more, MindMapNavigation.Move(tree, tree.Root.Children[1].Children![7], MindMapDirection.Down));

			// The way back leads to Z, the folder the row belongs to
			Assert.AreSame(tree.Root.Children[1], MindMapNavigation.Move(tree, more, MindMapDirection.Left));
		}

		[TestMethod]
		public void Move_Left_EntersWithTheLeftKey()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			var left = MindMapGrowthDirection.Left;

			// A map that grows to the left is entered with the left key and left with the right one
			Assert.AreSame(a, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Left, growth: left));
			Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Left, growth: left));
			Assert.AreSame(a, MindMapNavigation.Move(tree, a.Children[0], MindMapDirection.Right, growth: left));
			Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Right, growth: left));   // Expanded: collapse in place

			tree.Toggle(a);
			Assert.IsFalse(a.IsExpanded);
			Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Left, growth: left));    // Collapsed: expand in place
		}

		[TestMethod]
		public void Move_Both_EntersTowardTheSideOfTheBranch()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			var b = tree.Root.Children[1];
			var both = MindMapGrowthDirection.Both;

			// A is on the right and b on the left: each is entered with the key that points at its side
			var sides = new[] { false, true };
			Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Right, both, sides));
			Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Left, both, sides));    // Expanded: collapse in place
			Assert.IsNull(MindMapNavigation.Move(tree, b, MindMapDirection.Left, both, sides));    // The left key enters a file, which has no children
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, b, MindMapDirection.Right, both, sides));

			// On the root each key points at the first child on its side
			Assert.AreSame(a, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Right, both, sides));
			Assert.AreSame(b, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Left, both, sides));

			// Every branch on the right, or no sides that match the children the root shows: the keys work
			// as in a map that grows to the right
			foreach (var onTheRight in new IReadOnlyList<bool>?[] { null, new[] { false, false }, new[] { false, true, false } })
			{
				Assert.AreSame(a, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Right, both, onTheRight));
				Assert.IsNull(MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Left, both, onTheRight));   // No child on the left: the root collapses in place
				Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, b, MindMapDirection.Left, both, onTheRight));
				Assert.IsNull(MindMapNavigation.Move(tree, b, MindMapDirection.Right, both, onTheRight));
			}
		}

		// Root → A (file), B (folder); B → b1 (folder), b2 (file); b1 → b1a (file). B is the branch on the left.
		[TestMethod]
		public void Move_Both_EntersTheFoldersBelowALeftBranchWithTheLeftKey()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, new[] { File(@"C:\Root\A"), Folder(@"C:\Root\B") });
			tree.SetChildren(tree.Root.Children![1], new[] { Folder(@"C:\Root\B\b1"), File(@"C:\Root\B\b2") }, expand: true);
			var b = tree.Root.Children[1];
			tree.SetChildren(b.Children![0], new[] { File(@"C:\Root\B\b1\b1a") }, expand: true);
			var b1 = b.Children[0];
			var b2 = b.Children[1];
			var b1a = b1.Children![0];
			var both = MindMapGrowthDirection.Both;

			// A on the right, B on the left
			var sides = new[] { false, true };

			// The left key goes into B and on into what lies below it; the right key is the way back
			Assert.AreSame(b, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Left, both, sides));
			Assert.AreSame(b1, MindMapNavigation.Move(tree, b, MindMapDirection.Left, both, sides));
			Assert.AreSame(b1a, MindMapNavigation.Move(tree, b1, MindMapDirection.Left, both, sides));
			Assert.AreSame(b1, MindMapNavigation.Move(tree, b1a, MindMapDirection.Right, both, sides));
			Assert.AreSame(b, MindMapNavigation.Move(tree, b2, MindMapDirection.Right, both, sides));
			Assert.IsNull(MindMapNavigation.Move(tree, b1, MindMapDirection.Right, both, sides));    // Expanded: collapse in place
			Assert.IsNull(MindMapNavigation.Move(tree, b, MindMapDirection.Right, both, sides));      // The same

			// A file below the left branch has no way in
			Assert.IsNull(MindMapNavigation.Move(tree, b1a, MindMapDirection.Left, both, sides));
			Assert.IsNull(MindMapNavigation.Move(tree, b2, MindMapDirection.Left, both, sides));

			// The branch on the right is entered with the right key
			Assert.AreSame(tree.Root.Children[0], MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Right, both, sides));

			// A folder below the left branch that is folded expands in place with the left key; the right key goes back to its parent
			tree.Toggle(b1);
			Assert.IsNull(MindMapNavigation.Move(tree, b1, MindMapDirection.Left, both, sides));
			Assert.AreSame(b, MindMapNavigation.Move(tree, b1, MindMapDirection.Right, both, sides));

			// The left key is a way in as far as the branch reaches, and the right one the way back
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, b1a, MindMapDirection.Left, both, sides));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, b1a, MindMapDirection.Right, both, sides));
		}

		[TestMethod]
		public void GoesIntoBranch_FollowsTheDirectionAndTheSide()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			var a1 = a.Children![0];
			var b = tree.Root.Children[1];
			var right = MindMapGrowthDirection.Right;
			var left = MindMapGrowthDirection.Left;
			var both = MindMapGrowthDirection.Both;

			// To the right: the right key is a way in and the left one the way back, wherever the keyboard is
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Right, right, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Left, right, null));
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, a1, MindMapDirection.Right, right, null));

			// To the left: the other way round
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Left, left, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Right, left, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a1, MindMapDirection.Right, left, null));

			// Both ways without sides, without a single one, or with sides that do not match the children the root shows:
			// every branch counts as on the right
			foreach (var sides in new IReadOnlyList<bool>?[] { null, (bool[])[], new[] { false }, new[] { false, true, false } })
			{
				Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Right, both, sides));
				Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Left, both, sides));
				Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, b, MindMapDirection.Right, both, sides));
				Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, b, MindMapDirection.Left, both, sides));
			}

			// Both ways on the root: each key points at the first child on its side, and is no way in without one
			var aRightBLeft = new[] { false, true };
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Right, both, aRightBLeft));
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Left, both, aRightBLeft));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Left, both, new[] { false, false }));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, tree.Root, MindMapDirection.Right, both, new[] { true, true }));

			// Anywhere else the key that points at the side of the node's branch is a way in, and the other one the way back
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.Right, both, aRightBLeft));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.Left, both, aRightBLeft));
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, a1, MindMapDirection.Right, both, aRightBLeft));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a1, MindMapDirection.Left, both, aRightBLeft));
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(tree, b, MindMapDirection.Left, both, aRightBLeft));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, b, MindMapDirection.Right, both, aRightBLeft));

			// A show-more row of the root takes the side it is drawn on, that of the real child shown before it
			var capped = new MindMapTree(Folder(@"C:\Root"), fileCap: 1);
			capped.SetChildren(capped.Root, new[] { Folder(@"C:\Root\A"), File(@"C:\Root\b"), File(@"C:\Root\c") });
			capped.SetChildren(capped.Root.Children![0], new[] { File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2") });
			capped.ExpandAfterLoad(capped.Root.Children[0]);
			var moreOfRoot = capped.Visible.Single(n => n.IsMoreFiles && n.Parent == capped.Root);
			var moreOfA = capped.Visible.Single(n => n.IsMoreFiles && n.Parent == capped.Root.Children[0]);

			// The root shows A on the right, b and the row after it on the left; the branch of A is on the right
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(capped, moreOfRoot, MindMapDirection.Left, both, new[] { false, true, true }));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(capped, moreOfRoot, MindMapDirection.Right, both, new[] { false, true, true }));
			Assert.IsTrue(MindMapNavigation.GoesIntoBranch(capped, moreOfA, MindMapDirection.Right, both, new[] { false, true, true }));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(capped, moreOfA, MindMapDirection.Left, both, new[] { false, true, true }));

			// The other keys point neither into a branch nor out of it
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.Up, right, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.Down, right, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.Home, right, null));
			Assert.IsFalse(MindMapNavigation.GoesIntoBranch(tree, a, MindMapDirection.End, right, null));
		}

		[TestMethod]
		public void Move_Left_CollapsesAnExpandedFolder_OrMovesToTheParent()
		{
			var tree = ThreeLevelTree();
			var a = tree.Root.Children![0];
			Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Left));           // Expanded: collapse in place
			Assert.AreSame(a, MindMapNavigation.Move(tree, a.Children![0], MindMapDirection.Left));
			tree.CollapseAll();
			Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, a, MindMapDirection.Left));   // Collapsed: back to the parent
		}
	}
}
