// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The shapes a mind map can be drawn in.
	/// </summary>
	public enum MindMapStructure
	{
		/// <summary>
		/// The root at the left, every level in a column of its own, joined by curves.
		/// </summary>
		MindMap,

		/// <summary>
		/// The root at the top, the children in a row below it, joined by right angles.
		/// </summary>
		OrgChart,

		/// <summary>
		/// One node per row, every level indented, joined by the guide of the parent.
		/// </summary>
		Tree,

		/// <summary>
		/// The root at the right of a spine, the branches as bones above and below it.
		/// </summary>
		Fishbone,

		/// <summary>
		/// The root at the left, every group of children behind a brace.
		/// </summary>
		Bracket,

		/// <summary>
		/// The children of the root along an axis, the newest first, each with its time; what a child shows hangs
		/// beside it the way a mind map does.
		/// </summary>
		Timeline,
	}
}
