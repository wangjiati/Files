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

		// A node that shows a translation and an AI summary writes a quote line for each below its heading
		[TestMethod]
		public void ExportMarkdown_WritesTheTranslationAndTheSummaryAsQuoteLines()
		{
			var tree = ThreeLevelTree();
			tree.Root.Item.TranslatedName = "译文";
			tree.Root.Item.AiSummary = "摘要";

			var text = MindMapExporter.ExportMarkdown(tree, includeAiLines: true);

			Assert.AreEqual("# Root\n> 译文\n> 摘要\n## A\n### a1\n### a2\n## b\n", text);
		}

		// Without the AI lines the Markdown holds the names alone, whatever the items carry
		[TestMethod]
		public void ExportMarkdown_WithoutAiLines_WritesTheNameOnly()
		{
			var tree = ThreeLevelTree();
			tree.Root.Item.TranslatedName = "译文";
			tree.Root.Item.AiSummary = "摘要";

			Assert.AreEqual("# Root\n## A\n### a1\n### a2\n## b\n", MindMapExporter.ExportMarkdown(tree));
		}

		[TestMethod]
		public void ExportMarkdown_WritesFullPropertiesAfterAiLinesInSelectionOrder()
		{
			var tree = ThreeLevelTree();
			tree.Root.Item.TranslatedName = "译文";
			tree.Root.Item.AiSummary = "摘要";

			var text = MindMapExporter.ExportMarkdown(tree, includeAiLines: true,
				getPropertyTexts: node => node == tree.Root ? ["大小 0 B", "备注 [原文](url)\n<标签> & *内容*"] : []);

			Assert.AreEqual("# Root\n> 译文\n> 摘要\n> 大小 0 B\n> 备注 \\[原文\\](url) \\<标签\\> \\& \\*内容\\*\n## A\n### a1\n### a2\n## b\n", text);
		}

		[TestMethod]
		public void ExportMarkdown_RequestsPropertiesOnlyForShownRealNodesWithoutAi()
		{
			var tree = new MindMapTree(Folder(@"C:\Root"));
			tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());

			var text = MindMapExporter.ExportMarkdown(tree, getPropertyTexts: node =>
			{
				Assert.IsFalse(node.IsMore);
				return ["Size 0 B"];
			});

			Assert.AreEqual(9, text.Split('\n').Count(line => line == "> Size 0 B"));
		}

		// A node deeper than six levels is a list item, and the quote lines below it line up with its text
		[TestMethod]
		public void ExportMarkdown_IndentsTheQuoteLinesUnderAListItem()
		{
			var tree = new MindMapTree(Folder(@"C:\L1"));
			var node = tree.Root;
			for (var level = 2; level <= 7; level++)
			{
				tree.SetChildren(node, [Folder($@"C:\L{level}")]);
				tree.ExpandAfterLoad(node);
				node = node.Children![0];
			}

			node.Item.TranslatedName = "译文";
			node.Item.AiSummary = "摘要";

			var quotes = MindMapExporter.ExportMarkdown(tree, includeAiLines: true)
				.Split('\n')
				.Where(line => line.Contains('>'))
				.ToList();

			// The item of a level seven node is indented by two spaces and its text begins two further on
			Assert.AreEqual(2, quotes.Count);
			Assert.IsTrue(quotes.All(line => line.StartsWith("    > ", System.StringComparison.Ordinal)));
		}

		// A summary with line breaks stays on one quote line, so that none of it falls out of the list
		[TestMethod]
		public void ExportMarkdown_WritesASummaryWithLineBreaksOnOneQuoteLine()
		{
			var tree = new MindMapTree(Folder(@"C:\L1"));
			var node = tree.Root;
			for (var level = 2; level <= 7; level++)
			{
				tree.SetChildren(node, [Folder($@"C:\L{level}")]);
				tree.ExpandAfterLoad(node);
				node = node.Children![0];
			}

			node.Item.AiSummary = "第一行\r\n第二行\n第三行\r末行";

			Assert.AreEqual(
				"# L1\n## L2\n### L3\n#### L4\n##### L5\n###### L6\n  - L7\n    > 第一行  第二行 第三行 末行\n",
				MindMapExporter.ExportMarkdown(tree, includeAiLines: true));
		}
	}
}
