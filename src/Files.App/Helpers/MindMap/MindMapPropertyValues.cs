// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using System.Globalization;

namespace Files.App.Helpers
{
	public static class MindMapPropertyValues
	{
		public static bool NeedsLoad(string id)
			=> ColumnValueHelper.IsShellPropertyColumn(id);

		public static string? GetText(ListedItem item, string id)
		{
			if (id is DetailsLayoutColumnIds.DateModified or DetailsLayoutColumnIds.DateCreated)
			{
				var axis = id == DetailsLayoutColumnIds.DateCreated ? MindMapTimeAxis.Created : MindMapTimeAxis.Modified;
				var time = MindMapTimelineOrder.TimeOf(item, axis);
				if (time == DateTimeOffset.MinValue)
					return null;

				// Expanded folders can have the raw timestamps without the main list's date labels.
				var label = ColumnValueHelper.GetText(item, id);
				return string.IsNullOrWhiteSpace(label) ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : label;
			}

			if (id == DetailsLayoutColumnIds.Size && item.IsCalculatingSize)
				return null;

			if (id == DetailsLayoutColumnIds.Status && !item.SyncStatusUI.LoadSyncStatus)
				return null;

			var text = ColumnValueHelper.GetText(item, id);
			if (!string.IsNullOrWhiteSpace(text))
				return text;

			// Some folder extensions provide only a raw value, without a display formatter.
			if (!NeedsLoad(id) || item.ShellPropertyValues is not { } values || !values.TryGetValue(id, out var property))
				return null;

			var fallback = property.Value switch
			{
				string[] strings => string.Join("; ", strings.Where(value => !string.IsNullOrWhiteSpace(value))),
				string value => value,
				bool or IFormattable => Convert.ToString(property.Value, CultureInfo.CurrentCulture),
				_ => null,
			};
			return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
		}
	}
}
