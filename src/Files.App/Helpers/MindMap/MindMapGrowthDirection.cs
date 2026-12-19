// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The ways the branches of a mind map grow out of its root.
	/// </summary>
	public enum MindMapGrowthDirection
	{
		/// <summary>
		/// Every branch grows to the right of the root.
		/// </summary>
		Right,

		/// <summary>
		/// Every branch grows to the left of the root.
		/// </summary>
		Left,

		/// <summary>
		/// The branches grow to the left and to the right of the root.
		/// </summary>
		Both,
	}
}
