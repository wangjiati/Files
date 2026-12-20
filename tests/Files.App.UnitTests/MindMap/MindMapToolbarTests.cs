// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App;
using Files.App.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapToolbarTests
	{
		private static readonly MindMapTimelineOrientation[] BothOrientations =
			[MindMapTimelineOrientation.Horizontal, MindMapTimelineOrientation.Vertical];

		[TestMethod]
		public void TimeAxisChoices_NameTheModifiedAndTheCreatedTime()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimeAxisModified, Strings.MindMapTimeAxisCreated },
				MindMapToolbar.TimeAxisChoices.ToArray());
		}

		[TestMethod]
		public void OrientationChoices_NameTheTwoWaysTheAxisLies()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimelineHorizontal, Strings.MindMapTimelineVertical },
				MindMapToolbar.OrientationChoices.ToArray());
		}

		[TestMethod]
		public void DirectionChoices_FollowTheWayTheMapGrows()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapDirectionRight, Strings.MindMapDirectionLeft, Strings.MindMapDirectionBoth },
				MindMapToolbar.DirectionChoices.ToArray());
		}

		[TestMethod]
		public void FlowChoices_AlongASidewaysAxis_NameTheWayTimeRuns()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimelineFlowForward, Strings.MindMapTimelineFlowBackward },
				MindMapToolbar.FlowChoices(MindMapTimelineOrientation.Horizontal).ToArray());
		}

		[TestMethod]
		public void FlowChoices_AlongAnUprightAxis_NameTheWayTimeRuns()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimelineFlowDown, Strings.MindMapTimelineFlowUp },
				MindMapToolbar.FlowChoices(MindMapTimelineOrientation.Vertical).ToArray());
		}

		[TestMethod]
		public void PlacementChoices_AlongASidewaysAxis_NameTheSidesOfTheAxis()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimelineTop, Strings.MindMapTimelineBottom, Strings.MindMapTimelineBoth },
				MindMapToolbar.PlacementChoices(MindMapTimelineOrientation.Horizontal).ToArray());
		}

		[TestMethod]
		public void PlacementChoices_AlongAnUprightAxis_NameTheSidesOfTheAxis()
		{
			CollectionAssert.AreEqual(
				new[] { Strings.MindMapTimelineRight, Strings.MindMapTimelineLeft, Strings.MindMapTimelineBoth },
				MindMapToolbar.PlacementChoices(MindMapTimelineOrientation.Vertical).ToArray());
		}

		[TestMethod]
		public void Choices_ListEveryValueOnce()
		{
			// The index of a choice is the value it stands for, so no value may lack a choice or get two
			foreach (var orientation in BothOrientations)
			{
				Assert.AreEqual(Enum.GetValues<MindMapTimelineFlow>().Length, MindMapToolbar.FlowChoices(orientation).Count);
				Assert.AreEqual(Enum.GetValues<MindMapTimelinePlacement>().Length, MindMapToolbar.PlacementChoices(orientation).Count);
			}

			Assert.AreEqual(Enum.GetValues<MindMapTimeAxis>().Length, MindMapToolbar.TimeAxisChoices.Count);
			Assert.AreEqual(Enum.GetValues<MindMapTimelineOrientation>().Length, MindMapToolbar.OrientationChoices.Count);
			Assert.AreEqual(Enum.GetValues<MindMapGrowthDirection>().Length, MindMapToolbar.DirectionChoices.Count);
		}

		[TestMethod]
		public void ValueAt_GivesTheValueItsIndexStandsFor()
		{
			foreach (var axis in Enum.GetValues<MindMapTimeAxis>())
				Assert.AreEqual(axis, MindMapToolbar.ValueAt<MindMapTimeAxis>(MindMapToolbar.TimeAxisChoices, (int)axis));

			foreach (var orientation in Enum.GetValues<MindMapTimelineOrientation>())
				Assert.AreEqual(orientation, MindMapToolbar.ValueAt<MindMapTimelineOrientation>(MindMapToolbar.OrientationChoices, (int)orientation));

			foreach (var direction in Enum.GetValues<MindMapGrowthDirection>())
				Assert.AreEqual(direction, MindMapToolbar.ValueAt<MindMapGrowthDirection>(MindMapToolbar.DirectionChoices, (int)direction));

			foreach (var orientation in BothOrientations)
			{
				foreach (var flow in Enum.GetValues<MindMapTimelineFlow>())
					Assert.AreEqual(flow, MindMapToolbar.ValueAt<MindMapTimelineFlow>(MindMapToolbar.FlowChoices(orientation), (int)flow));

				foreach (var placement in Enum.GetValues<MindMapTimelinePlacement>())
					Assert.AreEqual(placement, MindMapToolbar.ValueAt<MindMapTimelinePlacement>(MindMapToolbar.PlacementChoices(orientation), (int)placement));
			}
		}

		[TestMethod]
		public void ValueAt_GivesNothingWhenNoChoiceIsMade()
		{
			// A box that gets its items loses its selection, which it reports as the index -1
			Assert.IsNull(MindMapToolbar.ValueAt<MindMapTimeAxis>(MindMapToolbar.TimeAxisChoices, -1));
		}

		[TestMethod]
		public void ValueAt_GivesNothingForAnIndexPastTheChoices()
		{
			var choices = MindMapToolbar.TimeAxisChoices;

			Assert.IsNull(MindMapToolbar.ValueAt<MindMapTimeAxis>(choices, choices.Count));
			Assert.IsNull(MindMapToolbar.ValueAt<MindMapTimeAxis>(choices, int.MaxValue));
		}

		[TestMethod]
		public void ShowsFileListExport_InAFolderThatIsNotShownAsAMindMap()
		{
			Assert.IsTrue(MindMapToolbar.ShowsFileListExport(isNotHome: true, isMindMapLayout: false));
		}

		[TestMethod]
		public void ShowsFileListExport_NotInHome()
		{
			Assert.IsFalse(MindMapToolbar.ShowsFileListExport(isNotHome: false, isMindMapLayout: false));
		}

		[TestMethod]
		public void ShowsFileListExport_NotInAMindMap_WhichOffersTheFileListInItsOwnExportMenu()
		{
			Assert.IsFalse(MindMapToolbar.ShowsFileListExport(isNotHome: true, isMindMapLayout: true));
		}
	}
}
