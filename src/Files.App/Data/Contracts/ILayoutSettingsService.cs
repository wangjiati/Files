// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface ILayoutSettingsService : IBaseSettingsService, INotifyPropertyChanged
	{
		/// <summary>
		/// Sync folder preferences across all directories
		/// </summary>
		bool SyncFolderPreferencesAcrossDirectories { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the default layout mode.
		/// </summary>
		FolderLayoutModes DefaultLayoutMode { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the default sorting option.
		/// </summary>
		SortOption DefaultSortOption { get; set; }

		/// <summary>
		/// Gets or sets the column that items are sorted by when the default sort option is a column
		/// </summary>
		string DefaultSortColumnId { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the default sorting direction.
		/// </summary>
		SortDirection DefaultDirectorySortDirection { get; set; }

		/// <summary>
		/// Gets or sets a value indicating if directories should be sorted alongside files by.
		/// </summary>
		bool DefaultSortDirectoriesAlongsideFiles { get; set; }

		/// <summary>
		/// Gets or sets a value indicating if files should be sorted first.
		/// </summary>
		bool DefaultSortFilesFirst { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the default grouping option.
		/// </summary>
		GroupOption DefaultGroupOption { get; set; }

		/// <summary>
		/// Gets or sets the column that items are grouped by when the default group option is a column
		/// </summary>
		string DefaultGroupColumnId { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the default grouping direction.
		/// </summary>
		SortDirection DefaultDirectoryGroupDirection { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the unit for grouping by date.
		/// </summary>
		GroupByDateUnit DefaultGroupByDateUnit { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the date column should be visible by default.
		/// </summary>
		bool ShowDateColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the date created column should be visible by default.
		/// </summary>
		bool ShowDateCreatedColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the type column should be visible by default.
		/// </summary>
		bool ShowTypeColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the size column should be visible by default.
		/// </summary>
		bool ShowSizeColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the git status column should be visible by default.
		/// </summary>
		bool ShowGitStatusColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the git last commit date column should be visible by default.
		/// </summary>
		bool ShowGitLastCommitDateColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the git last commit message column should be visible by default.
		/// </summary>
		bool ShowGitLastCommitMessageColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the git last commit author column should be visible by default.
		/// </summary>
		bool ShowGitCommitAuthorColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the git last commit SHA column should be visible by default.
		/// </summary>
		bool ShowGitLastCommitShaColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the filetag column should be visible by default.
		/// </summary>
		bool ShowFileTagColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the date deleted column should be visible by default.
		/// </summary>
		bool ShowDateDeletedColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the path column should be visible by default.
		/// </summary>
		bool ShowPathColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the original path column should be visible by default.
		/// </summary>
		bool ShowOriginalPathColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the sync status column should be visible by default.
		/// </summary>
		bool ShowSyncStatusColumn { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the git status column
		/// </summary>
		double GitStatusColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the commit date column
		/// </summary>
		double GitLastCommitDateColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the commit message column
		/// </summary>
		double GitLastCommitMessageColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the git author column
		/// </summary>
		double GitCommitAuthorColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the git sha column
		/// </summary>
		double GitLastCommitShaColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating tags column's default width
		/// </summary>
		double TagColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating name column's default width
		/// </summary>
		double NameColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets the default order of the Details layout columns
		/// </summary>
		List<string>? ColumnOrder { get; set; }

		/// <summary>
		/// Gets or sets the Windows property columns shown by default in the Details layout
		/// </summary>
		List<string>? DefaultPropertyColumns { get; set; }

		/// <summary>
		/// Gets or sets a value indicating date modified column's default width
		/// </summary>
		double DateModifiedColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating item type column's default width
		/// </summary>
		double TypeColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating date created column's default width
		/// </summary>
		double DateCreatedColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating size column's default width
		/// </summary>
		double SizeColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating date deleted column's default width
		/// </summary>
		double DateDeletedColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating sync status column's default width
		/// </summary>
		double SyncStatusColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating path column's default width
		/// </summary>
		double PathColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating original path column's default width
		/// </summary>
		double OriginalPathColumnWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not columns in the Details layout should
		/// automatically resize to fit content on navigation, item add/remove, and rename.
		/// </summary>
		bool AutoSizeColumnsInDetailsLayout { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether row numbers are shown in the Details layout.
		/// </summary>
		bool ShowRowNumbersInDetailsLayout { get; set; }

		/// <summary>
		/// Item size in the Details View
		/// </summary>
		DetailsViewSizeKind DetailsViewSize { get; set; }

		/// <summary>
		/// Item size in the List View
		/// </summary>
		ListViewSizeKind ListViewSize { get; set; }

		/// <summary>
		/// Item size in the Cards View
		/// </summary>
		CardsViewSizeKind CardsViewSize { get; set; }

		/// <summary>
		/// Item size in the Grid View
		/// </summary>
		GridViewSizeKind GridViewSize { get; set; }

		/// <summary>
		/// Item size in the Columns View
		/// </summary>
		ColumnsViewSizeKind ColumnsViewSize { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the number of levels the mind map shows initially.
		/// </summary>
		int MindMapInitialDepth { get; set; }

		/// <summary>
		/// Gets or sets the number of file rows a folder shows in the mind map before the rest are
		/// reached through the show-more row.
		/// </summary>
		int MindMapMaxFileRows { get; set; }

		/// <summary>
		/// Gets or sets the number of subfolder rows a folder shows in the mind map before the rest
		/// are reached through the show-more row.
		/// </summary>
		int MindMapMaxFolderRows { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the zoom of the mind map, in percent.
		/// </summary>
		double MindMapZoomPercent { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether or not the mind map colors its branches.
		/// </summary>
		bool MindMapBranchColors { get; set; }

		/// <summary>The selected node properties in display order, including per-property position overrides.</summary>
		List<string>? MindMapProperties { get; set; }

		/// <summary>The position of node properties without an override.</summary>
		MindMapPropertyPosition MindMapPropertyPosition { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the shape the mind map is drawn in.
		/// </summary>
		MindMapStructure MindMapStructure { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the time the timeline of the mind map sorts its items by.
		/// </summary>
		MindMapTimeAxis MindMapTimeAxis { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether the axis of the timeline runs from side to side or from top to bottom.
		/// </summary>
		MindMapTimelineOrientation MindMapTimelineOrientation { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the way time runs along the axis of the timeline.
		/// </summary>
		MindMapTimelineFlow MindMapTimelineFlow { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the sides of the axis the items of the timeline stand on.
		/// </summary>
		MindMapTimelinePlacement MindMapTimelinePlacement { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the way the branches of the mind map grow out of the root.
		/// </summary>
		MindMapGrowthDirection MindMapDirection { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the colors the mind map is drawn in.
		/// </summary>
		MindMapThemePreset MindMapThemePreset { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the widest a node of the mind map may be, in pixels.
		/// A name that does not fit is cut off.
		/// </summary>
		int MindMapMaxNodeWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the radius of the corners of a node of the mind map, in pixels.
		/// </summary>
		int MindMapCornerRadius { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the lines that join the nodes of the mind map, in pixels.
		/// </summary>
		double MindMapConnectorWidth { get; set; }

		/// <summary>
		/// Gets or sets a value indicating the width of the border of a node of the mind map, in pixels.
		/// </summary>
		double MindMapBorderWidth { get; set; }
	}
}
