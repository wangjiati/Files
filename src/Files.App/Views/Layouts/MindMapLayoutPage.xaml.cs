// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Concurrent;
using CommunityToolkit.WinUI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;
using WinRT;

namespace Files.App.Views.Layouts
{
	/// <summary>
	/// Represents the browser page of Mind Map View
	/// </summary>
	[WinRT.GeneratedBindableCustomProperty([], [])]
	public sealed partial class MindMapLayoutPage : BaseGroupableLayoutPage
	{
		// Fields

		// Counts the sessions: a load that belongs to an earlier one draws nothing
		private int generation;
		private CancellationTokenSource loadCts = new();

		private bool isRemovingRootFromSelection;
		private bool redrawPending;

		private readonly Brush rootBackgroundBrush;
		private readonly Brush rootForegroundBrush;
		private readonly Brush textBrush;
		private readonly Brush folderBackgroundBrush;
		private readonly Brush folderBorderBrush;
		private readonly Brush connectorBrush;
		private readonly Brush transparentBrush;

		// Properties

		/// <summary>
		/// The mind map of the folder that is open, or null before the first session.
		/// </summary>
		internal MindMapTree? Tree { get; private set; }

		/// <summary>
		/// The nodes that are drawn, the root not counted.
		/// </summary>
		internal int VisibleNodeCount => Tree is null ? 0 : Tree.Visible.Count - 1;

		public ScrollViewer? ContentScroller { get; private set; }

		protected override ListViewBase ListViewBase => FileList;
		protected override SemanticZoom RootZoom => MapZoom;

		// Constructor

		public MindMapLayoutPage() : base()
		{
			InitializeComponent();

			rootBackgroundBrush = GetBrush("MindMapRootBackgroundBrush");
			rootForegroundBrush = GetBrush("MindMapRootForegroundBrush");
			textBrush = GetBrush("MindMapTextBrush");
			folderBackgroundBrush = GetBrush("MindMapFolderBackgroundBrush");
			folderBorderBrush = GetBrush("MindMapFolderBorderBrush");
			connectorBrush = GetBrush("MindMapConnectorBrush");
			transparentBrush = GetBrush("MindMapTransparentBrush");
		}

		// Methods

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		private Brush GetBrush(string key) => (Brush)Resources[key];

		protected override void ItemManipulationModel_ScrollIntoViewInvoked(object? sender, ListedItem e)
		{
			FileList.ScrollIntoView(e);
		}

		protected override void ItemManipulationModel_ScrollToTopInvoked(object? sender, EventArgs e)
		{
			// The map starts at its top-left corner, where the root is
			ContentScroller?.ChangeView(0, 0, null, true);
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		protected override void ItemManipulationModel_FocusSelectedItemsInvoked(object? sender, EventArgs e)
		{
			if (SelectedItems.Any())
			{
				FileList.ScrollIntoView(SelectedItems.Last());
				(FileList.ContainerFromItem(SelectedItems.Last()) as ListViewItem)?.Focus(FocusState.Keyboard);
			}
		}

		protected override void ItemManipulationModel_AddSelectedItemInvoked(object? sender, ListedItem e)
		{
			if ((NextRenameIndex != 0 && TryStartRenameNextItem(e)) || (!FileList?.Items.Contains(e) ?? true))
				return;

			FileList!.SelectedItems.Add(e);
		}

		protected override void ItemManipulationModel_RemoveSelectedItemInvoked(object? sender, ListedItem e)
		{
			if (FileList?.Items.Contains(e) ?? false)
				FileList.SelectedItems.Remove(e);
		}

		protected override void OnSelectionChanged(SelectionChangedEventArgs e)
		{
			var rootItem = Tree?.Root.Item;

			// The root stands for the folder that is open, so commands must never get hold of it.
			// Removing it raises SelectionChanged again, which must not come back here.
			if (isRemovingRootFromSelection || rootItem is null || !e.AddedItems.Contains(rootItem))
				return;

			isRemovingRootFromSelection = true;
			try
			{
				FileList.SelectedItems.Remove(rootItem);
			}
			finally
			{
				isRemovingRootFromSelection = false;
			}
		}

		// The base class reads the collection view, which this page never fills: its rows come from the tree
		protected override IEnumerable<ListedItem> GetAllItems()
			=> Tree?.Visible.Select(node => node.Item) ?? [];

		protected override void FileList_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
		}

		protected override void OnNavigatedTo(NavigationEventArgs eventArgs)
		{
			base.OnNavigatedTo(eventArgs);

			var shellViewModel = (ParentShellPageInstance
				?? throw new InvalidOperationException("The mind map layout must be associated with a shell page."))
				.GetRequiredShellViewModel();

			shellViewModel.ItemLoadStatusChanged += ShellViewModel_ItemLoadStatusChanged;
			shellViewModel.DirectoryInfoUpdated += ShellViewModel_DirectoryInfoUpdated;
			LayoutSettingsService.PropertyChanged += LayoutSettingsService_PropertyChanged;

			// Switching layouts in place keeps the list that is already loaded
			if (eventArgs.Parameter is NavigationArguments { IsLayoutSwitch: true })
				StartSession();
		}

		protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
		{
			generation++;
			loadCts.Cancel();
			redrawPending = false;
			Unsubscribe();

			base.OnNavigatingFrom(e);
		}

		public override void Dispose()
		{
			// A load that is still running draws nothing: the page is going away
			generation++;
			loadCts.Cancel();
			redrawPending = false;

			Unsubscribe();
			Bindings.StopTracking();
			base.Dispose();
		}

		// Unsubscribing twice is harmless: a page can be disposed without navigating away
		private void Unsubscribe()
		{
			if (ParentShellPageInstance?.ShellViewModel is { } shellViewModel)
			{
				shellViewModel.ItemLoadStatusChanged -= ShellViewModel_ItemLoadStatusChanged;
				shellViewModel.DirectoryInfoUpdated -= ShellViewModel_DirectoryInfoUpdated;
			}

			LayoutSettingsService.PropertyChanged -= LayoutSettingsService_PropertyChanged;
		}

		private void FileList_Loaded(object sender, RoutedEventArgs e)
		{
			ContentScroller = FileList.FindDescendant<ScrollViewer>(x => x.Name == "ScrollViewer");

			// Every redraw before this one found no panel to draw on
			Redraw();
		}

		private void LayoutSettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ILayoutSettingsService.MindMapZoomLevel))
				Redraw();
		}

		private void ShellViewModel_ItemLoadStatusChanged(object? sender, ItemLoadStatusChangedEventArgs e)
		{
			// Loads of other folders report here too while navigation is under way
			if (e.Status == ItemLoadStatusChangedEventArgs.ItemLoadStatus.Complete &&
				e.Path == ParentShellPageInstance?.ShellViewModel?.WorkingDirectory)
			{
				StartSession();
			}
		}

		private void ShellViewModel_DirectoryInfoUpdated(object? sender, EventArgs e)
		{
			var shellViewModel = ParentShellPageInstance?.ShellViewModel;

			if (shellViewModel is null)
				return;

			// Every batch of a running enumeration raises this event as well; the Complete event starts the session then
			if (shellViewModel.IsLoadingItems)
				return;

			// The end of a load and folder size updates raise it without a change. Keeping the tree keeps
			// what the user expanded; the map is reloaded only when the rows under the root really differ.
			if (Tree is not null && !HasRootContentChanged(shellViewModel))
				return;

			StartSession();
		}

		private void StartSession()
		{
			var shellViewModel = (ParentShellPageInstance
				?? throw new InvalidOperationException("The mind map layout must be associated with a shell page."))
				.GetRequiredShellViewModel();

			generation++;
			loadCts.Cancel();
			loadCts = new CancellationTokenSource();

			var rootItem = shellViewModel.CurrentFolder ?? CreateRootItem(shellViewModel);

			// The shell builds the current folder without an icon; marked uninitialized, its row loads one like any other
			rootItem.ItemPropertiesInitialized = false;

			var tree = new MindMapTree(rootItem);
			Tree = tree;
			tree.SetChildren(tree.Root, OrderChildren(shellViewModel.FilesAndFolders.ToList()));

			// The depth setting holds on entering the view
			tree.CollapseDeeperThan(LayoutSettingsService.MindMapInitialDepth);

			Redraw();
			_ = LoadLevelsAsync(LayoutSettingsService.MindMapInitialDepth);
		}

		private static ListedItem CreateRootItem(ShellViewModel shellViewModel)
		{
			var workingDirectory = shellViewModel.WorkingDirectory ?? string.Empty;
			var name = SystemIO.Path.GetFileName(workingDirectory.TrimEnd('\\'));

			return new ListedItem(null)
			{
				ItemPath = workingDirectory,
				PrimaryItemAttribute = StorageItemTypes.Folder,
				ItemType = "Folder",
				ItemNameRaw = string.IsNullOrEmpty(name) ? workingDirectory : name,
				Opacity = 1d,
			};
		}

		// The children in the order the tree shows them, which is the order of the folder's sort settings
		private List<ListedItem> OrderChildren(List<ListedItem> items)
		{
			var folderSettings = FolderSettings
				?? throw new InvalidOperationException("The mind map layout requires folder settings.");

			return SortingHelper.OrderFileList(
				items,
				folderSettings.DirectorySortOption,
				folderSettings.DirectorySortDirection,
				folderSettings.SortDirectoriesAlongsideFiles,
				folderSettings.SortFilesFirst,
				folderSettings.DirectorySortPropertyId).ToList();
		}

		// Whether the rows under the root would come out other than the ones the tree shows
		private bool HasRootContentChanged(ShellViewModel shellViewModel)
		{
			var shownPaths = Tree?.Root.Children?.Select(node => node.Item.ItemPath);

			if (shownPaths is null)
				return true;

			return !OrderChildren(shellViewModel.FilesAndFolders.ToList())
				.Select(item => item.ItemPath)
				.SequenceEqual(shownPaths);
		}

		internal async Task LoadLevelsAsync(int depth)
		{
			var tree = Tree;
			var shellViewModel = ParentShellPageInstance?.GetRequiredShellViewModel();

			if (tree is null || shellViewModel is null)
				return;

			try
			{
				depth = Math.Clamp(depth, 1, MindMapTree.MaxLevel);

				// The folders of the last level are boundary nodes: their children are not loaded
				for (var level = 2; level < depth; level++)
				{
					var folders = tree.GetFoldersToLoad(level);

					if (folders.Count == 0)
						break;

					var token = loadCts.Token;
					var session = generation;

					foreach (var folder in folders)
						tree.BeginLoad(folder);
					Redraw();

					// The enumeration runs on the thread pool: the tree is only touched back on the UI thread
					var results = new ConcurrentDictionary<MindMapNode, List<ListedItem>>();

					await Parallel.ForEachAsync(
						folders,
						new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token },
						async (folder, ct) =>
						{
							// A folder without a path cannot be enumerated; it stays as empty as an unreadable one
							if (string.IsNullOrEmpty(folder.Path))
							{
								results[folder] = [];
								return;
							}

							results[folder] = await shellViewModel.ListFolderItemsAsync(folder.Path, ct);
						});

					if (token.IsCancellationRequested || session != generation)
						return;

					foreach (var folder in folders)
						tree.SetChildren(folder, OrderChildren(results[folder]));

					tree.ExpandLoadedFolders(level);
					Redraw();
				}
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
		}

		internal void Redraw()
		{
			// A redraw rebuilds the rows and with them the rename box: it waits until the rename has ended
			if (IsRenamingItem)
			{
				redrawPending = true;
				return;
			}

			var panel = FileList.ItemsPanelRoot as MindMapPanel;
			var tree = Tree;

			if (panel is null || tree is null)
				return;

			panel.Tree = tree;
			panel.Zoom = MindMapZoomMetrics.Get(LayoutSettingsService.MindMapZoomLevel);
			panel.RootAtTop = true;

			var items = tree.Visible.Select(node => node.Item).ToList();

			// The rows can stay when they still show the same nodes, which is the case when handles
			// started spinning or the zoom changed: replacing the source would recycle every
			// container and queue every icon again for nothing
			if (FileList.Items.Cast<object>().SequenceEqual(items))
			{
				RefreshRowVisuals();
				UpdateItemCount();
				return;
			}

			// Replacing the source empties the selection: what is still drawn is selected again
			var visibleItems = items.ToHashSet();
			var selectedItems = SelectedItems.Where(item => item != tree.Root.Item && visibleItems.Contains(item)).ToList();

			FileList.ItemsSource = items;
			ItemManipulationModel.SetSelectedItems(selectedItems);

			UpdateItemCount();
		}

		// Brings the rows that are drawn up to date with their nodes
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private void RefreshRowVisuals()
		{
			var panel = FileList.ItemsPanelRoot;

			if (panel is null || Tree is not { } tree)
				return;

			foreach (var child in panel.Children)
			{
				if (child is ListViewItem { Content: ListedItem item } container &&
					tree.Find(item) is { } node)
				{
					ApplyNodeVisual(container, node);
				}
			}
		}

		// The status bar counts the nodes that are drawn, the root not included
		private void UpdateItemCount()
		{
			var visibleNodeCount = VisibleNodeCount;
			StatusBarViewModel.DirectoryItemCount = $"{visibleNodeCount} {Strings.Items.GetLocalizedFormatResource(visibleNodeCount)}";
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private new void FileList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
		{
			base.FileList_ContainerContentChanging(sender, args);

			if (args.InRecycleQueue || args.ItemContainer is not ListViewItem container)
				return;

			if (args.Item is ListedItem item && Tree?.Find(item) is { } node)
				ApplyNodeVisual(container, node);
		}

		// Reads the node and only sets the attached properties its template binds to
		private void ApplyNodeVisual(ListViewItem container, MindMapNode node)
		{
			var isRoot = node == Tree?.Root;
			var isFolder = node.IsFolder;
			var zoom = MindMapZoomMetrics.Get(LayoutSettingsService.MindMapZoomLevel);

			MindMapPanel.SetNodeBackground(container, isRoot ? rootBackgroundBrush : isFolder ? folderBackgroundBrush : transparentBrush);
			MindMapPanel.SetNodeBorderBrush(container, isFolder ? folderBorderBrush : transparentBrush);
			MindMapPanel.SetNodeForeground(container, isRoot ? rootForegroundBrush : textBrush);
			MindMapPanel.SetNameFontWeight(container, isRoot ? FontWeights.Bold : isFolder ? FontWeights.SemiBold : FontWeights.Normal);
			MindMapPanel.SetNameFontSize(container, zoom.FontSize + (isRoot ? 1 : 0));
			MindMapPanel.SetConnectorBrush(container, connectorBrush);
			MindMapPanel.SetIconSize(container, zoom.IconSize);
			MindMapPanel.SetNodeOpacity(container, 1d);

			MindMapPanel.SetHandleVisibility(container, node.IsExpandable ? Visibility.Visible : Visibility.Collapsed);
			MindMapPanel.SetIsHandleBusy(container, node.IsLoading);
			MindMapPanel.SetIsHandleOpen(container, node.IsExpanded);
			MindMapPanel.SetHandleToolTip(container, !node.IsLoaded
				? Strings.MindMapOpenNextLevel.GetLocalizedFormatResource(node.Level + 1)
				: node.IsExpanded ? Strings.MindMapCollapse.GetLocalizedResource() : Strings.MindMapExpand.GetLocalizedResource());

			var showChip = node.HiddenFileCount > 0 && !node.IsExpanded;

			MindMapPanel.SetChipText(container, showChip ? $"+{node.HiddenFileCount}" : string.Empty);
			MindMapPanel.SetChipToolTip(container, showChip ? Strings.MindMapMoreFiles.GetLocalizedFormatResource(node.HiddenFileCount) : string.Empty);
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private void Grid_Loaded(object sender, RoutedEventArgs e)
		{
			// This is the best way I could find to set the context flyout, as doing it in the styles isn't possible
			// because you can't use bindings in the setters
			DependencyObject item = VisualTreeHelper.GetParent(sender as Grid);

			while (item is not ListViewItem)
				item = VisualTreeHelper.GetParent(item);

			if (item is not ListViewItem itemContainer)
				return;

			// Rows are recycled, so a container that now shows the root, or anything the tree does not
			// know, must lose the menu it carried. The root stands for the folder that is open, and
			// its menu would act on that folder.
			var tree = Tree;
			var isItem = tree is not null &&
				itemContainer.Content is ListedItem content &&
				tree.Find(content) is { } node &&
				node != tree.Root;

			itemContainer.ContextFlyout = isItem ? ItemContextMenuFlyout : null;
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		[DynamicWindowsRuntimeCast(typeof(TextBlock))]
		[DynamicWindowsRuntimeCast(typeof(TextBox))]
		override public void StartRenameItem()
		{
			RenamingItem = SelectedItem;
			if (RenamingItem is null)
				return;

			int extensionLength = RenamingItem.FileExtension?.Length ?? 0;

			if (FileList.ContainerFromItem(RenamingItem) is not ListViewItem listViewItem)
				return;

			if (listViewItem.FindDescendant("ItemName") is not TextBlock textBlock)
				return;

			// FindName from inside the template's namescope realizes the x:Load-deferred text box
			if (textBlock.FindName("ListViewTextBoxItemName") is not TextBox textBox)
				return;

			var editText = ShouldShowExtensionInRename(RenamingItem) ? RenamingItem.ItemNameRaw! : textBlock.Text;

			textBox.Text = editText;
			OldItemName = editText;
			textBlock.Visibility = Visibility.Collapsed;
			textBox.Visibility = Visibility.Visible;

			if (textBox.FindParent<Grid>() is null)
			{
				textBlock.Visibility = Visibility.Visible;
				textBox.Visibility = Visibility.Collapsed;
				return;
			}

			textBox.Focus(FocusState.Pointer);
			textBox.LostFocus += RenameTextBox_LostFocus;
			textBox.KeyDown += RenameTextBox_KeyDown;

			int selectedTextLength = editText.Length;

			if (!RenamingItem.IsShortcut && (ShouldShowExtensionInRename(RenamingItem) || UserSettingsService.FoldersSettingsService.ShowFileExtensions))
				selectedTextLength -= extensionLength;

			textBox.Select(0, selectedTextLength);
			IsRenamingItem = true;

			renameTextBox = textBox;
			if (guardRenameFromDoubleClick)
				DeferRenameTextBoxHitTesting(textBox);
		}

		private void ItemNameTextBox_BeforeTextChanging(TextBox textBox, TextBoxBeforeTextChangingEventArgs args)
		{
			if (!IsRenamingItem)
				return;

			_ = ValidateItemNameInputTextAsync(textBox, args, (showError) =>
			{
				FileNameTeachingTip.Visibility = showError ? Visibility.Visible : Visibility.Collapsed;
				FileNameTeachingTip.IsOpen = showError;
			});
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		[DynamicWindowsRuntimeCast(typeof(TextBlock))]
		protected override void EndRename(TextBox textBox)
		{
			ListViewItem? listViewItem = FileList.ContainerFromItem(RenamingItem) as ListViewItem;

			if (textBox is null || listViewItem is null)
			{
				// NOTE: Navigating away, do nothing
			}
			else
			{
				TextBlock? textBlock = listViewItem.FindDescendant("ItemName") as TextBlock;

				textBox.Visibility = Visibility.Collapsed;

				if (textBlock is not null)
					textBlock.Visibility = Visibility.Visible;
			}

			// Unsubscribe from events
			if (textBox is not null)
			{
				textBox.LostFocus -= RenameTextBox_LostFocus;
				textBox.KeyDown -= RenameTextBox_KeyDown;
			}

			FileNameTeachingTip.IsOpen = false;
			IsRenamingItem = false;

			// The tree moved on while the rename was open. It comes before the focus below, which a
			// redraw afterwards would rebuild away
			if (redrawPending)
			{
				redrawPending = false;
				Redraw();
			}

			// Re-focus selected list item. The redraw may have replaced its container, so it is looked up again
			(FileList.ContainerFromItem(RenamingItem) as ListViewItem ?? listViewItem)?.Focus(FocusState.Programmatic);
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		protected override bool CanGetItemFromElement(object element)
			=> element is ListViewItem;
	}
}
