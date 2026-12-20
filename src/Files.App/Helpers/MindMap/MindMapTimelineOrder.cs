// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// Puts the children of a folder in the order of a timeline: by their time, the newest first. Items of the
	/// same time keep the order they came in, and an item without a time goes last.
	/// </summary>
	public static class MindMapTimelineOrder
	{
		// No file system holds a time before this one, so such a time means that the item has none
		private static readonly DateTimeOffset EarliestTime = new(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);

		/// <summary>
		/// The items in the order of their time on the axis, the newest first.
		/// </summary>
		public static List<ListedItem> Order(IReadOnlyList<ListedItem> items, MindMapTimeAxis axis)
			=> items.OrderByDescending(item => TimeOf(item, axis)).ToList();

		/// <summary>
		/// The time of the item on the axis, or <see cref="DateTimeOffset.MinValue"/> when it is unknown: the
		/// default, the smallest value a listing can hold, or one from the moment the file systems began
		/// or before.
		/// </summary>
		public static DateTimeOffset TimeOf(ListedItem item, MindMapTimeAxis axis)
		{
			var time = axis is MindMapTimeAxis.Created ? item.ItemDateCreatedReal : item.ItemDateModifiedReal;

			return time == default || time <= EarliestTime ? DateTimeOffset.MinValue : time;
		}
	}
}
