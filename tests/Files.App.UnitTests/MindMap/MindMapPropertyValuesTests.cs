// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.App.Data.Items;
using Files.App.Helpers;
using Files.App.Utils;
using Files.App.Utils.Shell;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using Windows.Storage;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapPropertyValuesTests
	{
		[TestMethod]
		public void Size_UsesOnlyAnAvailableLabelAndKeepsZero()
		{
			var item = new ListedItem(null) { PrimaryItemAttribute = StorageItemTypes.Folder };
			Assert.IsFalse(MindMapPropertyValues.NeedsLoad(DetailsLayoutColumnIds.Size));
			Assert.IsNull(MindMapPropertyValues.GetText(item, DetailsLayoutColumnIds.Size));

			item.FileSize = "0 B";
			Assert.AreEqual("0 B", MindMapPropertyValues.GetText(item, DetailsLayoutColumnIds.Size));
			item.IsCalculatingSize = true;
			Assert.IsNull(MindMapPropertyValues.GetText(item, DetailsLayoutColumnIds.Size));
		}

		[TestMethod]
		public void Dates_OmitUnknownTimesAndFormatNestedItemsWithoutLabels()
		{
			var item = new ListedItem(null)
			{
				ItemDateModifiedReal = new DateTimeOffset(new DateTime(2026, 12, 26, 14, 30, 0, DateTimeKind.Local)).ToUniversalTime(),
				ItemDateCreatedReal = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero),
			};

			Assert.IsFalse(MindMapPropertyValues.NeedsLoad(DetailsLayoutColumnIds.DateModified));
			Assert.AreEqual("2026-12-26 14:30", MindMapPropertyValues.GetText(item, DetailsLayoutColumnIds.DateModified));
			Assert.IsNull(MindMapPropertyValues.GetText(item, DetailsLayoutColumnIds.DateCreated));
		}

		[TestMethod]
		public void ExtensionValues_PreferDisplayTextAndKeepFalseZeroAndMultipleValues()
		{
			var item = new ListedItem(null)
			{
				ShellPropertyValues = new Dictionary<string, ShellPropertyValue>
				{
					["System.Image.Dimensions"] = new("300 × 400", "raw"),
					["System.Author"] = new(null, new[] { "Ada", "Jo" }),
					["Example.Flag"] = new(null, false),
					["Example.Count"] = new(null, 0),
					["Example.Unavailable"] = default,
				},
			};

			Assert.IsTrue(MindMapPropertyValues.NeedsLoad("Example.Flag"));
			Assert.AreEqual("300 × 400", MindMapPropertyValues.GetText(item, "System.Image.Dimensions"));
			Assert.AreEqual("Ada; Jo", MindMapPropertyValues.GetText(item, "System.Author"));
			Assert.AreEqual(bool.FalseString, MindMapPropertyValues.GetText(item, "Example.Flag"));
			Assert.AreEqual("0", MindMapPropertyValues.GetText(item, "Example.Count"));
			Assert.IsNull(MindMapPropertyValues.GetText(item, "Example.Unavailable"));
			Assert.IsNull(MindMapPropertyValues.GetText(item, "Example.Missing"));
		}

		[TestMethod]
		public void UnnamedProperty_RoundTripsItsFormatAndPropertyIds()
		{
			const string id = "{1030e3de-e68c-471c-bfe0-fba15a30f63e} 4294967295";
			Assert.IsTrue(MindMapPropertyValues.NeedsLoad(id));
			Assert.IsTrue(ShellPropertyCatalog.TryParseKey(id, out var key));
			Assert.AreEqual(id, ShellPropertyCatalog.FormatKey(key));
			Assert.IsFalse(ShellPropertyCatalog.TryParseKey("System.Author", out _));
			Assert.IsFalse(ShellPropertyCatalog.TryParseKey(id + "0", out _));
		}
	}
}
