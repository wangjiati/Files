// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.App.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using static Files.App.Helpers.MindMapPropertyPosition;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapPropertyLayoutTests
	{
		private static readonly MindMapZoomMetrics Metrics = MindMapZoomMetrics.Natural;

		[TestMethod]
		public void PositionOverrideAndOrderSurviveReload()
		{
			var choices = MindMapPropertySettings.Decode(["System.Size|Right", "", "System.Author", "system.size", "Vendor.Tag|Unknown", "System.Title|Bottom"]);

			Assert.AreEqual(4, choices.Count);
			Assert.AreEqual(Right, choices[0].Position);
			Assert.IsNull(choices[1].Position);
			Assert.IsNull(choices[2].Position);
			Assert.AreEqual(Bottom, choices[3].Position);
			CollectionAssert.AreEqual(new[] { "System.Size|Right", "System.Author", "Vendor.Tag", "System.Title|Bottom" },
				MindMapPropertySettings.Encode(choices));
		}

		[TestMethod]
		public void FourPositionsLeaveNameAndAiLinesIntact()
		{
			var card = MindMapPropertyLayout.Arrange([
				new("right", Right, 80), new("top", Top, 150), new("left", Left, 60),
				new("bottom", Bottom, 210), new("next", Bottom, 70)], 105, 64, 320, Metrics);

			Assert.AreEqual(118d, card.Height);
			Assert.AreEqual(18d, card.NameY);
			Assert.IsTrue(card.NameWidth >= 105);
			Assert.IsTrue(card.Lines[0].X > card.NameX + card.NameWidth);
			Assert.IsTrue(card.Lines[1].Y < card.NameY);
			Assert.IsTrue(card.Lines[2].X + card.Lines[2].Width < card.NameX);
			Assert.IsTrue(card.Lines[3].Y > card.NameY + 64);
			Assert.AreEqual(18d, card.Lines[4].Y - card.Lines[3].Y);
			Assert.IsTrue(card.Lines.All(line => line.X >= 0 && line.X + line.Width <= card.Width));
		}

		[TestMethod]
		public void NarrowCardsStackSidesInSelectionOrderWithoutChangingPreferences()
		{
			MindMapPropertyField[] fields = [new("right", Right, 110), new("bottom", Bottom, 90), new("left", Left, 110)];
			var narrow = MindMapPropertyLayout.Arrange(fields, 90, 28, 100, Metrics);
			Assert.AreEqual(82d, narrow.Height);
			Assert.AreEqual(0d, narrow.NameX);
			Assert.IsTrue(narrow.Lines[0].Y < narrow.Lines[1].Y && narrow.Lines[1].Y < narrow.Lines[2].Y);
			Assert.IsTrue(narrow.Lines.All(line => line.X == 0 && line.Width == 100));

			var wide = MindMapPropertyLayout.Arrange(fields, 90, 28, 360, Metrics);
			Assert.AreEqual(46d, wide.Height);
			Assert.IsTrue(wide.NameX > 0);
			Assert.IsTrue(wide.Lines[0].X > wide.NameX);
		}

		[TestMethod]
		public void LongSideFieldsStayWithinTheCapAndReserveRoomForTheName()
		{
			var fields = Enumerable.Range(0, 24).Select(i => new MindMapPropertyField(i.ToString(), i % 2 == 0 ? Left : Right, 600)).ToArray();
			var card = MindMapPropertyLayout.Arrange(fields, 420, 28, 240, Metrics);

			Assert.AreEqual(240d, card.Width);
			Assert.IsTrue(card.NameWidth >= 72);
			Assert.AreEqual(28d + 11 * 18, card.Height);
			Assert.AreEqual(fields.Length, card.Lines.Length);
			Assert.IsTrue(card.Lines.All(line => line.Width > 0 && line.X + line.Width <= card.Width && line.Y > 0 && line.Y < card.Height));
		}
	}
}
