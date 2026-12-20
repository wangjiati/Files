// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// Where the items of a timeline stand about its axis.
	/// </summary>
	public enum MindMapTimelinePlacement
	{
		/// <summary>
		/// Every item on the first side: above a horizontal axis, right of an upright one.
		/// </summary>
		Top,

		/// <summary>
		/// Every item on the second side: below a horizontal axis, left of an upright one.
		/// </summary>
		Bottom,

		/// <summary>
		/// The items take turns between the two sides, from the first one.
		/// </summary>
		Both,
	}
}
