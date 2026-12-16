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
	public sealed class MindMapExporterTests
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
		public void ExportMarkdown_UsesHeadingsAndTrailingNewline()
		{
			var text = MindMapExporter.ExportMarkdown(ThreeLevelTree());
			Assert.AreEqual("# Root\n## A\n### a1\n### a2\n## b\n", text);
		}

		[TestMethod]
		public void ExportMarkdown_DeeperThanSixLevels_BecomesIndentedList()
		{
			var tree = new MindMapTree(Folder(@"C:\L1"));
			var node = tree.Root;
			for (var level = 2; level <= 8; level++)
			{
				tree.SetChildren(node, [Folder($@"C:\L{level}")]);
				tree.ExpandAfterLoad(node);
				node = node.Children![0];
			}
			StringAssert.Contains(MindMapExporter.ExportMarkdown(tree), "###### L6\n  - L7\n    - L8\n");
		}

		[TestMethod]
		public void ExportMarkdown_OnlyIncludesVisibleNodes()
		{
			var tree = ThreeLevelTree();
			tree.CollapseAll();
			Assert.AreEqual("# Root\n## A\n## b\n", MindMapExporter.ExportMarkdown(tree));
		}

		[TestMethod]
		public void ExportMarkdown_LeavesOutTheShowMoreRow()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());

			var lines = MindMapExporter.ExportMarkdown(tree).Split('\n');
			Assert.AreEqual(10, lines.Length); // root + 8 shown files + trailing empty line
			Assert.IsFalse(lines.Any(line => line.Contains("Show more", System.StringComparison.OrdinalIgnoreCase)));
		}
	}
}
