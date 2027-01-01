// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Services.Settings
{
	internal sealed partial class LayoutSettingsService : BaseObservableJsonSettings, ILayoutSettingsService
	{
		public LayoutSettingsService(ISettingsSharingContext settingsSharingContext)
		{
			// Register root
			RegisterSettingsContext(settingsSharingContext);
		}

		public bool SyncFolderPreferencesAcrossDirectories
		{
			get => Get(false);
			set => Set(value);
		}

		public FolderLayoutModes DefaultLayoutMode
		{
			get => GetEnum(FolderLayoutModes.Adaptive);
			set => Set((long)value);
		}

		public SortOption DefaultSortOption
		{
			get => GetEnum(SortOption.Name);
			set => Set((long)value);
		}

		public string DefaultSortColumnId
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		public SortDirection DefaultDirectorySortDirection
		{
			get => GetEnum(SortDirection.Ascending);
			set => Set((long)value);
		}

		public bool DefaultSortDirectoriesAlongsideFiles
		{
			get => Get(false);
			set => Set(value);
		}

		public bool DefaultSortFilesFirst
		{
			get => Get(false);
			set => Set(value);
		}

		public GroupOption DefaultGroupOption
		{
			get => GetEnum(GroupOption.None);
			set => Set((long)value);
		}

		public string DefaultGroupColumnId
		{
			get => Get(string.Empty) ?? string.Empty;
			set => Set(value);
		}

		public SortDirection DefaultDirectoryGroupDirection
		{
			get => GetEnum(SortDirection.Ascending);
			set => Set((long)value);
		}

		public GroupByDateUnit DefaultGroupByDateUnit
		{
			get => GetEnum(GroupByDateUnit.Year);
			set => Set((long)value);
		}

		public double GitStatusColumnWidth
		{
			get => Get(80d);
			set
			{
				if (ShowGitStatusColumn)
					Set(value);
			}
		}

		public double GitLastCommitDateColumnWidth
		{
			get => Get(140d);
			set
			{
				if (ShowGitLastCommitDateColumn)
					Set(value);
			}
		}

		public double GitLastCommitMessageColumnWidth
		{
			get => Get(140d);
			set
			{
				if (ShowGitLastCommitMessageColumn)
					Set(value);
			}
		}

		public double GitCommitAuthorColumnWidth
		{
			get => Get(140d);
			set
			{
				if (ShowGitCommitAuthorColumn)
					Set(value);
			}
		}

		public double GitLastCommitShaColumnWidth
		{
			get => Get(80d);
			set
			{
				if (ShowGitLastCommitShaColumn)
					Set(value);
			}
		}

		public double TagColumnWidth
		{
			get => Get(140d);
			set
			{
				if (ShowFileTagColumn)
					Set(value);
			}
		}

		public double NameColumnWidth
		{
			get => Get(240d);
			set => Set(value);
		}

		public List<string>? ColumnOrder
		{
			get => Get<List<string>>(null);
			set => Set(value);
		}

		public List<string>? DefaultPropertyColumns
		{
			get => Get<List<string>>(null);
			set => Set(value);
		}

		public double DateModifiedColumnWidth
		{
			get => Get(200d);
			set
			{
				if (ShowDateColumn)
					Set(value);
			}
		}

		public double TypeColumnWidth
		{
			get => Get(140d);
			set
			{
				if (ShowTypeColumn)
					Set(value);
			}
		}

		public double DateCreatedColumnWidth
		{
			get => Get(200d);
			set
			{
				if (ShowDateCreatedColumn)
					Set(value);
			}
		}

		public double SizeColumnWidth
		{
			get => Get(100d);
			set
			{
				if (ShowSizeColumn)
					Set(value);
			}
		}

		public double DateDeletedColumnWidth
		{
			get => Get(200d);
			set
			{
				if (ShowDateDeletedColumn)
					Set(value);
			}
		}

		public double PathColumnWidth
		{
			get => Get(200d);
			set
			{
				if (ShowPathColumn)
					Set(value);
			}
		}

		public double OriginalPathColumnWidth
		{
			get => Get(200d);
			set
			{
				if (ShowOriginalPathColumn)
					Set(value);
			}
		}

		public double SyncStatusColumnWidth
		{
			get => Get(50d);
			set
			{
				if (ShowSyncStatusColumn)
					Set(value);
			}
		}

		public bool ShowDateColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowDateCreatedColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowTypeColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowSizeColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowGitStatusColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowGitLastCommitDateColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowGitLastCommitMessageColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowGitCommitAuthorColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowGitLastCommitShaColumn
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowFileTagColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowDateDeletedColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowPathColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowOriginalPathColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool ShowSyncStatusColumn
		{
			get => Get(true);
			set => Set(value);
		}

		public bool AutoSizeColumnsInDetailsLayout
		{
			get => Get(false);
			set => Set(value);
		}

		public bool ShowRowNumbersInDetailsLayout
		{
			get => Get(true);
			set => Set(value);
		}

		public DetailsViewSizeKind DetailsViewSize
		{
			get => Get(DetailsViewSizeKind.Small);
			set => Set(value);
		}

		public ListViewSizeKind ListViewSize
		{
			get => Get(ListViewSizeKind.Small);
			set => Set(value);
		}

		public CardsViewSizeKind CardsViewSize
		{
			get => Get(CardsViewSizeKind.Small);
			set => Set(value);
		}

		public GridViewSizeKind GridViewSize
		{
			get => Get(GridViewSizeKind.Large);
			set => Set(value);
		}

		public ColumnsViewSizeKind ColumnsViewSize
		{
			get => Get(ColumnsViewSizeKind.Small);
			set => Set(value);
		}

		public int MindMapInitialDepth
		{
			get => Math.Clamp(Get(MindMapTree.DefaultInitialDepth), 1, MindMapTree.MaxLevel);
			set => Set(Math.Clamp(value, 1, MindMapTree.MaxLevel));
		}

		public int MindMapMaxFileRows
		{
			get => Math.Clamp(Get(MindMapTree.DefaultFileCap), MindMapTree.MinFileCap, MindMapTree.MaxFileCap);
			set => Set(Math.Clamp(value, MindMapTree.MinFileCap, MindMapTree.MaxFileCap));
		}

		public int MindMapMaxFolderRows
		{
			get => Math.Clamp(Get(MindMapTree.DefaultFolderCap), MindMapTree.MinFolderCap, MindMapTree.MaxFolderCap);
			set => Set(Math.Clamp(value, MindMapTree.MinFolderCap, MindMapTree.MaxFolderCap));
		}

		public double MindMapZoomPercent
		{
			get => Math.Clamp(Get(MindMapZoomMetrics.DefaultPercent), MindMapZoomMetrics.MinPercent, MindMapZoomMetrics.MaxPercent);
			set => Set(Math.Clamp(value, MindMapZoomMetrics.MinPercent, MindMapZoomMetrics.MaxPercent));
		}

		public bool MindMapBranchColors
		{
			get => Get(true);
			set => Set(value);
		}

		public List<string>? MindMapProperties
		{
			get => Get<List<string>>(null);
			set => Set(value);
		}

		public MindMapPropertyPosition MindMapPropertyPosition
		{
			get => (MindMapPropertyPosition)Get((long)MindMapPropertyPosition.Bottom) switch
			{
				MindMapPropertyPosition.Top => MindMapPropertyPosition.Top,
				MindMapPropertyPosition.Left => MindMapPropertyPosition.Left,
				MindMapPropertyPosition.Right => MindMapPropertyPosition.Right,
				_ => MindMapPropertyPosition.Bottom,
			};
			set => Set((long)value);
		}

		public MindMapStructure MindMapStructure
		{
			get => (MindMapStructure)Get((long)MindMapStructure.MindMap);
			set => Set((long)value);
		}

		public MindMapTimeAxis MindMapTimeAxis
		{
			get => (MindMapTimeAxis)Get((long)MindMapTimeAxis.Modified);
			set => Set((long)value);
		}

		public MindMapTimelineOrientation MindMapTimelineOrientation
		{
			get => (MindMapTimelineOrientation)Get((long)MindMapTimelineOrientation.Horizontal);
			set => Set((long)value);
		}

		public MindMapTimelineFlow MindMapTimelineFlow
		{
			get => (MindMapTimelineFlow)Get((long)MindMapTimelineFlow.Forward);
			set => Set((long)value);
		}

		public MindMapTimelinePlacement MindMapTimelinePlacement
		{
			get => (MindMapTimelinePlacement)Get((long)MindMapTimelinePlacement.Both);
			set => Set((long)value);
		}

		public MindMapGrowthDirection MindMapDirection
		{
			get => (MindMapGrowthDirection)Get((long)MindMapGrowthDirection.Right);
			set => Set((long)value);
		}

		public MindMapThemePreset MindMapThemePreset
		{
			get => (MindMapThemePreset)Get((long)MindMapThemePreset.System);
			set => Set((long)value);
		}

		public int MindMapMaxNodeWidth
		{
			get => Math.Clamp(Get(MindMapStyle.DefaultMaxNodeWidth), MindMapStyle.MinMaxNodeWidth, MindMapStyle.MaxMaxNodeWidth);
			set => Set(Math.Clamp(value, MindMapStyle.MinMaxNodeWidth, MindMapStyle.MaxMaxNodeWidth));
		}

		public int MindMapCornerRadius
		{
			get => Math.Clamp(Get(MindMapStyle.DefaultCornerRadius), MindMapStyle.MinCornerRadius, MindMapStyle.MaxCornerRadius);
			set => Set(Math.Clamp(value, MindMapStyle.MinCornerRadius, MindMapStyle.MaxCornerRadius));
		}

		public double MindMapConnectorWidth
		{
			get => Math.Clamp(Get(MindMapStyle.DefaultConnectorWidth), MindMapStyle.MinConnectorWidth, MindMapStyle.MaxConnectorWidth);
			set => Set(Math.Clamp(value, MindMapStyle.MinConnectorWidth, MindMapStyle.MaxConnectorWidth));
		}

		public double MindMapBorderWidth
		{
			get => Math.Clamp(Get(MindMapStyle.DefaultBorderWidth), MindMapStyle.MinBorderWidth, MindMapStyle.MaxBorderWidth);
			set => Set(Math.Clamp(value, MindMapStyle.MinBorderWidth, MindMapStyle.MaxBorderWidth));
		}

		protected override void RaiseOnSettingChangedEvent(object sender, SettingChangedEventArgs e)
		{
			base.RaiseOnSettingChangedEvent(sender, e);
		}
	}
}
