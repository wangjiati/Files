// Copyright (c) Files Community
// Licensed under the MIT License.

using Windows.Storage;

namespace Files.App.Utils.Storage
{
	public static class SortingHelper
	{
		private static object? OrderByNameFunc(ListedItem item)
			=> NaturalStringComparer.GetSortKey(item.ItemNameRaw);

		public static Func<ListedItem, object?> GetSortFunc(SortOption directorySortOption)
		{
			return directorySortOption switch
			{
				SortOption.Name => OrderByNameFunc,
				SortOption.DateModified => item => item.ItemDateModifiedReal,
				SortOption.DateCreated => item => item.ItemDateCreatedReal,
				SortOption.FileType => item => NaturalStringComparer.GetSortKey(item.ItemType),
				SortOption.Size => item => item.FileSizeBytes,
				SortOption.SyncStatus => item => item.SyncStatusString,
				SortOption.FileTag => item => item.FileTags?.FirstOrDefault(),
				SortOption.Path => item => item.ItemPath,
				SortOption.OriginalFolder => item => (item as RecycleBinItem)?.ItemOriginalFolder,
				SortOption.DateDeleted => item => (item as RecycleBinItem)?.ItemDateDeletedReal,
				_ => item => item.Name,
			};
		}

		/// <summary>
		/// Builds a comparison equivalent to the ordering produced by <see cref="OrderFileList"/> with the
		/// same options, including the folder/file priority clause, the file-tag empty-last clause and the
		/// natural-name tiebreak. Used to place single items into an already ordered list.
		/// </summary>
		public static Comparison<ListedItem> GetFileListComparison(SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			var orderFunc = GetSortFunc(directorySortOption);
			if (directorySortOption == SortOption.FileTag)
				orderFunc = GetFileTagOrderFunc();
			var naturalStringComparer = NaturalStringComparer.GetForProcessor();
			var descending = directorySortDirection == SortDirection.Descending;

			return (x, y) =>
			{
				if (!sortDirectoriesAlongsideFiles)
				{
					var priority = Prioritize(x).CompareTo(Prioritize(y));
					if (priority != 0)
						return priority;
				}

				// FileTag sorting keeps untagged items last regardless of the direction
				if (directorySortOption == SortOption.FileTag)
				{
					var emptyLast = (orderFunc(x) is null).CompareTo(orderFunc(y) is null);
					if (emptyLast != 0)
						return emptyLast;
				}

				// Name and type keys are natural sort keys (byte[]), which only the natural comparer reads
				var result = directorySortOption is SortOption.Name or SortOption.FileType
					? naturalStringComparer.Compare(orderFunc(x), orderFunc(y))
					: CompareSortKeys(orderFunc(x), orderFunc(y));
				if (result != 0)
					return descending ? -result : result;

				if (directorySortOption == SortOption.Name)
					return 0;

				result = naturalStringComparer.Compare(OrderByNameFunc(x), OrderByNameFunc(y));
				return descending ? -result : result;
			};

			// Mirrors PrioritizeFilesOrFolders in OrderFileList
			bool Prioritize(ListedItem item)
				=> (item.PrimaryItemAttribute == StorageItemTypes.File || item.IsShortcut || item.IsArchive) ^ sortFilesFirst;
		}

		// Mirrors OrderBy(orderFunc): Comparer<object>.Default orders nulls first, then by IComparable
		private static int CompareSortKeys(object? x, object? y)
		{
			if (x is null && y is null)
				return 0;
			if (x is null)
				return -1;
			if (y is null)
				return 1;
			return ((IComparable)x).CompareTo(y);
		}

		// Shared by OrderFileList and GetFileListComparison so both order tags the same way
		private static Func<ListedItem, object?> GetFileTagOrderFunc()
		{
			// Order by the position of the first shown tag in the user's tag list
			var tagOrder = new Dictionary<string, int>();
			foreach (var tag in Ioc.Default.GetRequiredService<IFileTagsSettingsService>().FileTagList)
				tagOrder.TryAdd(tag.Uid ?? string.Empty, tagOrder.Count);

			return item => item.FileTags is { Length: > 0 } uids ? uids.Min(uid => tagOrder.GetValueOrDefault(uid, int.MaxValue)) : null;
		}

		public static IEnumerable<ListedItem> OrderFileList(IList<ListedItem> filesAndFolders, SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst, string? sortPropertyId = null)
		{
			var orderFunc = GetSortFunc(directorySortOption);
			if (directorySortOption == SortOption.FileTag)
				orderFunc = GetFileTagOrderFunc();
			var naturalStringComparer = NaturalStringComparer.GetForProcessor();

			// Function to prioritize folders (if sortFilesFirst is false) or files (if sortFilesFirst is true)
			bool PrioritizeFilesOrFolders(ListedItem listedItem)
				=> (listedItem.PrimaryItemAttribute == StorageItemTypes.File || listedItem.IsShortcut || listedItem.IsArchive) ^ sortFilesFirst;

			IOrderedEnumerable<ListedItem> ordered;

			if (directorySortOption == SortOption.Property && !string.IsNullOrEmpty(sortPropertyId))
			{
				var columnComparer = new ColumnValueComparer(naturalStringComparer);
				object? GetColumnValue(ListedItem item) => ColumnValueHelper.GetValue(item, sortPropertyId);
				bool IsColumnValueEmpty(ListedItem item) => ColumnValueHelper.IsEmpty(GetColumnValue(item));

				ordered = sortDirectoriesAlongsideFiles
					? filesAndFolders.OrderBy(IsColumnValueEmpty)
					: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenBy(IsColumnValueEmpty);

				ordered = directorySortDirection == SortDirection.Ascending
					? ordered.ThenBy(GetColumnValue, columnComparer)
					: ordered.ThenByDescending(GetColumnValue, columnComparer);
			}
			else if (directorySortDirection == SortDirection.Ascending)
			{
				ordered = directorySortOption switch
				{
					SortOption.Name or SortOption.FileType => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(orderFunc, naturalStringComparer)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenBy(orderFunc, naturalStringComparer),

					SortOption.FileTag => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(x => orderFunc(x) is null).ThenBy(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenBy(x => orderFunc(x) is null)
							.ThenBy(orderFunc),

					_ => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenBy(orderFunc)
				};
			}
			else
			{
				ordered = directorySortOption switch
				{
					SortOption.Name or SortOption.FileType => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderByDescending(orderFunc, naturalStringComparer)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenByDescending(orderFunc, naturalStringComparer),

					SortOption.FileTag => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(x => orderFunc(x) is null)
							.ThenByDescending(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenBy(x => orderFunc(x) is null)
							.ThenByDescending(orderFunc),

					_ => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderByDescending(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenByDescending(orderFunc)
				};
			}

			// Further order by name if applicable
			if (directorySortOption != SortOption.Name)
			{
				ordered = directorySortDirection == SortDirection.Ascending
					? ordered.ThenBy(OrderByNameFunc, naturalStringComparer)
					: ordered.ThenByDescending(OrderByNameFunc, naturalStringComparer);
			}

			return ordered;
		}
	}
}
