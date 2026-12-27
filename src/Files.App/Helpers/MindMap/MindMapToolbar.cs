// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// What the toolbar of the mind map shows. The choices of a setting of a structure are listed in the order
	/// of its values, so that the index of a choice is the value it stands for, and each choice is the key of
	/// the string that names it. A mind map offers the export of the file list in its own menu, so the base bar
	/// shows its own button for it everywhere else.
	/// </summary>
	public static class MindMapToolbar
	{
		// The choices of a setting stand in the order of its values, so that the index of a choice is the value
		// it stands for. Each choice is the key of the string that names it.

		public static IReadOnlyList<string> PropertyPositionChoices { get; } =
			[Strings.MindMapTimelineBottom, Strings.MindMapTimelineTop, Strings.MindMapTimelineLeft, Strings.MindMapTimelineRight];

		/// <summary>The times a timeline sorts its items by.</summary>
		public static IReadOnlyList<string> TimeAxisChoices { get; } = [Strings.MindMapTimeAxisModified, Strings.MindMapTimeAxisCreated];

		/// <summary>The two ways the axis of a timeline lies.</summary>
		public static IReadOnlyList<string> OrientationChoices { get; } = [Strings.MindMapTimelineHorizontal, Strings.MindMapTimelineVertical];

		/// <summary>The ways the mind map grows.</summary>
		public static IReadOnlyList<string> DirectionChoices { get; } = [Strings.MindMapDirectionRight, Strings.MindMapDirectionLeft, Strings.MindMapDirectionBoth];

		/// <summary>
		/// The ways time runs along the axis: from the left to the right and back along an axis that lies
		/// sideways, from the top to the bottom and back along an upright one.
		/// </summary>
		public static IReadOnlyList<string> FlowChoices(MindMapTimelineOrientation orientation)
			=> orientation == MindMapTimelineOrientation.Horizontal
				? [Strings.MindMapTimelineFlowForward, Strings.MindMapTimelineFlowBackward]
				: [Strings.MindMapTimelineFlowDown, Strings.MindMapTimelineFlowUp];

		/// <summary>
		/// The sides of the axis the items can stand on: the first side is the top of an axis that lies
		/// sideways and the right of an upright one, the second is the bottom and the left, and then both.
		/// </summary>
		public static IReadOnlyList<string> PlacementChoices(MindMapTimelineOrientation orientation)
			=> orientation == MindMapTimelineOrientation.Horizontal
				? [Strings.MindMapTimelineTop, Strings.MindMapTimelineBottom, Strings.MindMapTimelineBoth]
				: [Strings.MindMapTimelineRight, Strings.MindMapTimelineLeft, Strings.MindMapTimelineBoth];

		/// <summary>
		/// The value the choice at an index of a list of choices stands for, or null when no choice is made or
		/// the index is past the choices.
		/// </summary>
		public static T? ValueAt<T>(IReadOnlyList<string> choices, int index) where T : struct, Enum
			=> index >= 0 && index < choices.Count ? (T)(object)index : null;

		/// <summary>
		/// Whether the base bar shows its own button for the export of the file list: everywhere but Home, and
		/// not in a mind map, which offers the file list in its export menu.
		/// </summary>
		public static bool ShowsFileListExport(bool isNotHome, bool isMindMapLayout)
			=> isNotHome && !isMindMapLayout;
	}
}
