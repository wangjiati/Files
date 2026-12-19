// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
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
		public void LineOffsets_PutsATranslationOneLineBelowTheName()
		{
			var item = File(@"C:\Root\a.txt");
			item.TranslatedName = "甲.txt";

			var offsets = MindMapAiLines.LineOffsets(MindMapZoomMetrics.Natural, item, isMore: false);

			Assert.AreEqual(18, offsets.Translation);
			Assert.AreEqual(0, offsets.Summary);
		}

		[TestMethod]
		public void LineOffsets_PutsASummaryWithoutATranslationOneLineBelowTheName()
		{
			var item = Folder(@"C:\Root\A");
			item.AiSummary = "摘要";

			var offsets = MindMapAiLines.LineOffsets(MindMapZoomMetrics.Natural, item, isMore: false);

			Assert.AreEqual(0, offsets.Translation);
			Assert.AreEqual(18, offsets.Summary);
		}

		[TestMethod]
		public void LineOffsets_PutsASummaryOneLineBelowTheTranslation()
		{
			var item = Folder(@"C:\Root\A");
			item.TranslatedName = "甲";
			item.AiSummary = "摘要";

			var offsets = MindMapAiLines.LineOffsets(MindMapZoomMetrics.Natural, item, isMore: false);

			Assert.AreEqual(18, offsets.Translation);
			Assert.AreEqual(36, offsets.Summary);
		}

		// The translation of a name that reads the same in the target language is not drawn, so the summary takes its line
		[TestMethod]
		public void LineOffsets_PutsASummaryOneLineBelowTheNameWhenTheTranslationIsTheName()
		{
			var item = Folder(@"C:\Root\文档");
			item.TranslatedName = "文档";
			item.AiSummary = "摘要";

			var offsets = MindMapAiLines.LineOffsets(MindMapZoomMetrics.Natural, item, isMore: false);

			Assert.AreEqual(0, offsets.Translation);
			Assert.AreEqual(18, offsets.Summary);
		}

		// Whatever lines a node shows, the lowest one lies inside a card as high as its line count makes it
		[TestMethod]
		public void LineOffsets_KeepTheLowestLineInsideTheCard()
		{
			var zoom = MindMapZoomMetrics.Natural;
			var translation = File(@"C:\Root\a.txt");
			translation.TranslatedName = "甲.txt";
			var summary = Folder(@"C:\Root\A");
			summary.AiSummary = "摘要";
			var both = Folder(@"C:\Root\文档");
			both.TranslatedName = "甲";
			both.AiSummary = "摘要";

			foreach (var item in new[] { File(@"C:\Root\b.txt"), translation, summary, both })
			{
				var offsets = MindMapAiLines.LineOffsets(zoom, item, isMore: false);
				double lowest = zoom.NodeHeight / 2 + Math.Max(offsets.Translation, offsets.Summary) + (zoom.FontSize + 4) / 2;

				Assert.IsTrue(lowest <= MindMapAiLines.NodeHeight(zoom, MindMapAiLines.LineCount(item, isMore: false)), item.ItemNameRaw);
			}
		}

		[TestMethod]
		public void MatchesQuery_FindsTheQueryInATranslation()
		{
			var item = File(@"C:\Root\a.txt");
			item.TranslatedName = "Annual Report.txt";

			Assert.IsTrue(MindMapAiLines.MatchesQuery(item, isMore: false, "ANNUAL report"));
		}

		[TestMethod]
		public void MatchesQuery_FindsTheQueryInASummary()
		{
			var item = Folder(@"C:\Root\A");
			item.AiSummary = "Quarterly reports";

			Assert.IsTrue(MindMapAiLines.MatchesQuery(item, isMore: false, "  REPORT "));
		}

		// A translation that reads like the name is not drawn, so the query finds the name alone
		[TestMethod]
		public void MatchesQuery_DoesNotFindTheQueryInATranslationThatIsTheName()
		{
			var item = File(@"C:\Root\README");
			item.TranslatedName = "readme";

			Assert.IsFalse(MindMapAiLines.MatchesQuery(item, isMore: false, "readme"));
		}

		[TestMethod]
		public void MatchesQuery_DoesNotLookAtTheLinesOfAShowMoreRow()
		{
			var item = Folder(@"C:\Root\A");
			item.TranslatedName = "甲";
			item.AiSummary = "摘要";

			Assert.IsFalse(MindMapAiLines.MatchesQuery(item, isMore: true, "甲"));
			Assert.IsFalse(MindMapAiLines.MatchesQuery(item, isMore: true, "摘要"));
		}

		[TestMethod]
		public void MatchesQuery_DoesNotFindTheQueryInALineThatIsNotDrawn()
		{
			var item = Folder(@"C:\Root\A");
			item.TranslatedName = "甲";
			item.TranslatedNameError = "失败";
			item.AiSummary = "摘要";

			Assert.IsFalse(MindMapAiLines.MatchesQuery(item, isMore: false, "甲"));
			Assert.IsFalse(MindMapAiLines.MatchesQuery(item, isMore: false, "乙"));
		}
	}
}
