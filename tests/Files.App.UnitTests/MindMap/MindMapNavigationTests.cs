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
		public void Move_SkipsTheShowMoreRows()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
			var f8 = tree.Root.Children![7];
			Assert.IsTrue(tree.Visible.Any(n => n.IsMoreFiles));

			Assert.AreEqual(f8, MindMapNavigation.Move(tree, tree.Root.Children[6], MindMapDirection.Down));
			Assert.IsNull(MindMapNavigation.Move(tree, f8, MindMapDirection.Down));
			Assert.AreEqual(f8, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.End));

			var folders = new MindMapTree(Folder(@"C:\Root"));
			folders.SetChildren(folders.Root, Enumerable.Range(1, 9).Select(i => Folder($@"C:\Root\D{i}")).ToList());
			var d8 = folders.Root.Children![7];
			Assert.IsTrue(folders.Visible.Any(n => n.IsMoreFolders));
			Assert.IsNull(MindMapNavigation.Move(folders, d8, MindMapDirection.Down));
			Assert.AreEqual(d8, MindMapNavigation.Move(folders, folders.Root, MindMapDirection.End));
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
