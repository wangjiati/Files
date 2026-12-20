// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	internal interface IAiItemSource
	{
		/// <summary>
		/// Gets the items that are drawn right now.
		/// The list is read by a background thread, so it must not change while it is read.
		/// </summary>
		IReadOnlyList<ListedItem> GetItems();

		/// <summary>
		/// Occurs after the drawn items changed.
		/// </summary>
		event EventHandler? ItemsChanged;
	}
}
