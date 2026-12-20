// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapTimelineOrderTests
	{
		private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

		private static ListedItem File(string name, DateTimeOffset? modified = null, DateTimeOffset? created = null) => new(null)
		{
			ItemPath = @"C:\Root\" + name,
			ItemNameRaw = name,
			PrimaryItemAttribute = StorageItemTypes.File,
			ItemType = "File",
			ItemDateModifiedReal = modified ?? default,
			ItemDateCreatedReal = created ?? default,
		};

		private static string[] Names(List<ListedItem> items)
			=> items.Select(item => item.ItemNameRaw ?? string.Empty).ToArray();

		[TestMethod]
		public void Order_PutsTheNewestFirst()
		{
			var items = new[]
			{
				File("a.txt", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)),
				File("b.txt", new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero)),
				File("c.txt", new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)),
			};

			CollectionAssert.AreEqual(new[] { "b.txt", "c.txt", "a.txt" }, Names(MindMapTimelineOrder.Order(items, MindMapTimeAxis.Modified)));
		}

		[TestMethod]
		public void Order_KeepsTheInputOrderOfItemsWithTheSameTime()
		{
			var items = new[] { File("b.txt", Noon), File("a.txt", Noon) };

			CollectionAssert.AreEqual(new[] { "b.txt", "a.txt" }, Names(MindMapTimelineOrder.Order(items, MindMapTimeAxis.Modified)));
		}

		[TestMethod]
		public void Order_PutsItemsWithoutATimeLast()
		{
			// No time at all, the smallest value a listing can hold, one from before the file systems began,
			// and one from their very first moment, which the date formats show nothing of either
			var items = new[]
			{
				File("none.txt"),
				File("old.txt", Noon.AddDays(-300)),
				File("min.txt", DateTimeOffset.MinValue),
				File("before.txt", new DateTimeOffset(1600, 12, 31, 23, 59, 0, TimeSpan.Zero)),
				File("new.txt", Noon),
				File("first.txt", new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero)),
			};

			CollectionAssert.AreEqual(
				new[] { "new.txt", "old.txt", "none.txt", "min.txt", "before.txt", "first.txt" },
				Names(MindMapTimelineOrder.Order(items, MindMapTimeAxis.Modified)));

			// A moment later the time counts, whatever the list makes of its year
			Assert.AreNotEqual(DateTimeOffset.MinValue, MindMapTimelineOrder.TimeOf(File("later.txt", new DateTimeOffset(1601, 1, 1, 0, 0, 1, TimeSpan.Zero)), MindMapTimeAxis.Modified));
		}

		[TestMethod]
		public void Order_UsesTheCreatedTimeWhenAsked()
		{
			var items = new[]
			{
				File("a.txt", modified: Noon, created: Noon.AddDays(-10)),
				File("b.txt", modified: Noon.AddDays(-10), created: Noon),
			};

			CollectionAssert.AreEqual(new[] { "a.txt", "b.txt" }, Names(MindMapTimelineOrder.Order(items, MindMapTimeAxis.Modified)));
			CollectionAssert.AreEqual(new[] { "b.txt", "a.txt" }, Names(MindMapTimelineOrder.Order(items, MindMapTimeAxis.Created)));
		}

		[TestMethod]
		public void Order_LeavesAnEmptyListAlone()
		{
			Assert.AreEqual(0, MindMapTimelineOrder.Order(Array.Empty<ListedItem>(), MindMapTimeAxis.Modified).Count);
		}
	}
}
