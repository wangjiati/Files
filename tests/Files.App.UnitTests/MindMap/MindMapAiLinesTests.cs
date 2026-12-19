// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapAiLinesTests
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

		[TestMethod]
		public void LineCount_IsOneWithoutTranslationAndSummary()
		{
			var item = File(@"C:\Root\a.txt");

			Assert.AreEqual(1, MindMapAiLines.LineCount(item, isMore: false));
		}

		[TestMethod]
		public void LineCount_IsTwoWithATranslationThatDiffersFromTheName()
		{
			var item = File(@"C:\Root\a.txt");
			item.TranslatedName = "甲.txt";

			Assert.AreEqual(2, MindMapAiLines.LineCount(item, isMore: false));
		}

		[TestMethod]
		public void LineCount_IsOneWhenTheTranslationOnlyDiffersInCaseOrSpaces()
		{
			var item = File(@"C:\Root\a.txt");
			item.ItemNameRaw = "Report.TXT";
			item.TranslatedName = "  report.txt  ";

			Assert.AreEqual(1, MindMapAiLines.LineCount(item, isMore: false));
		}

		[TestMethod]
		public void LineCount_IsThreeWithTranslationAndSummary()
		{
			var item = File(@"C:\Root\a.txt");
			item.TranslatedName = "甲.txt";
			item.AiSummary = "摘要";

			Assert.AreEqual(3, MindMapAiLines.LineCount(item, isMore: false));
		}

		[TestMethod]
		public void LineCount_LeavesOutALineThatFailed()
		{
			var translationFailed = File(@"C:\Root\a.txt");
			translationFailed.TranslatedName = "甲";
			translationFailed.TranslatedNameError = "失败";
			var summaryFailed = File(@"C:\Root\b.txt");
			summaryFailed.AiSummary = "摘要";
			summaryFailed.AiSummaryError = "失败";

			Assert.AreEqual(1, MindMapAiLines.LineCount(translationFailed, isMore: false));
			Assert.AreEqual(1, MindMapAiLines.LineCount(summaryFailed, isMore: false));
		}

		[TestMethod]
		public void LineCount_LeavesOutTheLinesOfAShowMoreRow()
		{
			var item = Folder(@"C:\Root\Folder");
			item.TranslatedName = "文件夹";
			item.AiSummary = "摘要";

			Assert.AreEqual(1, MindMapAiLines.LineCount(item, isMore: true));
		}

		[TestMethod]
		public void NodeHeight_GrowsByEighteenPerLine()
		{
			var zoom = MindMapZoomMetrics.Natural;

			Assert.AreEqual(28, MindMapAiLines.NodeHeight(zoom, 1));
			Assert.AreEqual(46, MindMapAiLines.NodeHeight(zoom, 2));
			Assert.AreEqual(64, MindMapAiLines.NodeHeight(zoom, 3));
		}

		[TestMethod]
		public void HasFailureToExplain_IsTrueForATranslationOrASummaryError()
		{
			var item = File(@"C:\Root\a.txt");

			Assert.IsFalse(MindMapAiLines.HasFailureToExplain(item));
			item.TranslatedNameError = "失败";
			Assert.IsTrue(MindMapAiLines.HasFailureToExplain(item));
			item.TranslatedNameError = null;
			item.AiSummaryError = "失败";
			Assert.IsTrue(MindMapAiLines.HasFailureToExplain(item));
			item.AiSummaryError = string.Empty;
			Assert.IsFalse(MindMapAiLines.HasFailureToExplain(item));
		}
	}
}
