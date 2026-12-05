// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Concurrent;
using CommunityToolkit.WinUI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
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

		// The depth the levels are loaded to. A change that arrives while a load runs is read at the next level.
		private int requestedDepth;
		private bool isLoadingLevels;
		private int loadingSession;

		// A click on the handle or the chip moves the rows at once, so a second click that comes fast
		// lands on another node: the list ignores taps for this long after such a click
		private const long InPlaceClickGuardMilliseconds = 500;
		private long inPlaceClickTicks;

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

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(HyperlinkButton))]
		protected override async void FileList_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (ParentShellPageInstance is null || IsRenamingItem)
				return;

			var ctrlPressed = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
			var shiftPressed = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
			var focusedElement = FocusManager.GetFocusedElement(MainWindow.Instance.Content.XamlRoot) as FrameworkElement;
			var isFooterFocused = focusedElement is HyperlinkButton;

			if (ctrlPressed && e.Key is VirtualKey.A)
			{
				e.Handled = true;

				var commands = Ioc.Default.GetRequiredService<ICommandManager>();
				var hotKey = new HotKey(Keys.A, KeyModifiers.Ctrl);

				await commands[hotKey].ExecuteAsync();
			}
			else if (e.Key == VirtualKey.Enter && !isFooterFocused && !e.KeyStatus.IsMenuKeyDown)
			{
				e.Handled = true;

				if (ctrlPressed && !shiftPressed)
				{
					var selectedItems = ParentShellPageInstance?.SlimContentPage?.SelectedItems
						?? throw new InvalidOperationException("The selected items are not available.");

					foreach (var folder in selectedItems.Where(file => file.PrimaryItemAttribute == StorageItemTypes.Folder))
					{
						await NavigationHelpers.OpenPathInNewTab(folder.ItemPath);
					}
				}
				else if (ctrlPressed && shiftPressed)
				{
					if (ParentShellPageInstance is { } parentShellPage &&
						SelectedItems.FirstOrDefault(item => item.PrimaryItemAttribute == StorageItemTypes.Folder) is { } folder)
					{
						NavigationHelpers.OpenInSecondaryPane(parentShellPage, folder);
					}
				}
			}
			else if (e.Key == VirtualKey.Enter && e.KeyStatus.IsMenuKeyDown)
			{
				FilePropertiesHelpers.OpenPropertiesWindow(ParentShellPageInstance);
				e.Handled = true;
			}
			else if (e.Key == VirtualKey.Space)
			{
				e.Handled = true;
			}
			else if (e.KeyStatus.IsMenuKeyDown && (e.Key == VirtualKey.Left || e.Key == VirtualKey.Right || e.Key == VirtualKey.Up))
			{
				// Unfocus the ListView so keyboard shortcut can be handled
				Focus(FocusState.Pointer);
			}
			else if (e.KeyStatus.IsMenuKeyDown && shiftPressed && e.Key == VirtualKey.Add)
			{
				// Unfocus the ListView so keyboard shortcut can be handled (alt + shift + "+")
				Focus(FocusState.Pointer);
			}
			else if (!shiftPressed && !e.KeyStatus.IsMenuKeyDown && GetDirection(e.Key) is { } direction && IsMapDirectionKey(direction))
			{
				// Shift leaves the range selection to the list; the Alt combinations are shortcuts of the shell.
				// The key is consumed before anything is awaited, so the list does not act on it meanwhile
				e.Handled = true;
				await NavigateAsync(direction);
			}
		}

		private static MindMapDirection? GetDirection(VirtualKey key) => key switch
		{
			VirtualKey.Up => MindMapDirection.Up,
			VirtualKey.Down => MindMapDirection.Down,
			VirtualKey.Left => MindMapDirection.Left,
			VirtualKey.Right => MindMapDirection.Right,
			VirtualKey.Home => MindMapDirection.Home,
			VirtualKey.End => MindMapDirection.End,
			_ => null,
		};

		// Whether a direction key does something in the map. With a selected node it always does, if only
		// to keep the selection at the top; without one it needs a node other than the root.
		private bool IsMapDirectionKey(MindMapDirection direction)
			=> Tree is { } tree && (GetSelectedNode(tree) is not null || GetUnselectedTarget(tree, direction) is not null);

		// The node of the selected item, or null while nothing is selected
		private MindMapNode? GetSelectedNode(MindMapTree tree)
			=> SelectedItem is { } selected ? tree.Find(selected) : null;

		// Where a key lands while nothing is selected: the first or the last node, the root left out
		private static MindMapNode? GetUnselectedTarget(MindMapTree tree, MindMapDirection direction)
			=> direction switch
			{
				MindMapDirection.End => tree.Visible.LastOrDefault(node => node != tree.Root),
				MindMapDirection.Up or MindMapDirection.Down or MindMapDirection.Home => tree.Visible.FirstOrDefault(node => node != tree.Root),
				_ => null,
			};

		// Moves the selection the way the direction key says. The root is never selected: Up and Left keep
		// the selection when they reach it, and Home goes to the first node instead.
		private async Task NavigateAsync(MindMapDirection direction)
		{
			if (Tree is not { } tree)
				return;

			var current = GetSelectedNode(tree);

			if (current is null)
			{
				var target = GetUnselectedTarget(tree, direction);

				if (target is null)
					return;

				ItemManipulationModel.SetSelectedItem(target.Item);
				ItemManipulationModel.FocusSelectedItems();
				return;
			}

			var next = MindMapNavigation.Move(tree, current, direction);

			if (next is null)
			{
				// A null result on Right or Left asks to expand or to collapse the node in place
				if (direction == MindMapDirection.Right && !current.IsExpanded && current.IsFolder)
				{
					var session = generation;

					await ToggleNodeAsync(current);

					// The page moved on while the folder loaded
					if (session != generation)
						return;
				}
				else if (direction == MindMapDirection.Left && current.IsExpanded && current.IsFolder)
				{
					tree.Toggle(current);
					Redraw();
				}

				// A toggled node rebuilt the rows: the keyboard goes on from the node that is still selected
				ItemManipulationModel.FocusSelectedItems();
				return;
			}

			if (next == tree.Root)
			{
				// Up and Left have reached the top of the map
				if (direction != MindMapDirection.Home)
					return;

				next = tree.Visible[1];
			}

			ItemManipulationModel.SetSelectedItem(next.Item);
			ItemManipulationModel.FocusSelectedItems();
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
			if (e.PropertyName == nameof(ILayoutSettingsService.MindMapInitialDepth))
			{
				// Collapsing first closes what a smaller depth takes away; expanding from the root then
				// opens again what a smaller depth had closed before
				if (Tree is { } tree)
				{
					tree.CollapseDeeperThan(LayoutSettingsService.MindMapInitialDepth);
					_ = ExpandAllAsync();
				}
			}
			else if (e.PropertyName == nameof(ILayoutSettingsService.MindMapZoomLevel))
			{
				Redraw();

				// The rows get their new size at the next layout pass: finish it first, so the row scrolls to where it is drawn now
				FileList.UpdateLayout();

				// Brings the first selected node back into view without moving the focus
				if (SelectedItems.FirstOrDefault() is { } first)
					ItemManipulationModel.ScrollIntoView(first);
			}
			else if (e.PropertyName == nameof(ILayoutSettingsService.MindMapBranchColors))
			{
				// The colors reach the rows through ApplyNodeVisual, which a redraw runs again
				Redraw();
			}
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

			// Some paths build the current folder without an opacity, and its default of 0 hides the card;
			// it is set here the way ResetItemOpacity sets it for the listed items
			rootItem.Opacity = rootItem.IsHiddenItem ? Constants.UI.DimItemOpacity : 1d;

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
			requestedDepth = Math.Clamp(depth, 1, MindMapTree.MaxLevel);

			var tree = Tree;
			var shellViewModel = ParentShellPageInstance?.GetRequiredShellViewModel();

			if (tree is null || shellViewModel is null)
				return;

			// The load that runs in this session reads the requested depth at every level, so a request
			// that arrives meanwhile only moves its target. A load of an earlier session holds no new one up.
			if (isLoadingLevels && loadingSession == generation)
				return;

			isLoadingLevels = true;
			var session = generation;
			loadingSession = session;

			try
			{
				// The folders of the last level are boundary nodes: their children are not loaded
				for (var level = 2; level < requestedDepth; level++)
				{
					var folders = tree.GetFoldersToLoad(level);

					// A level with nothing to load says nothing about the levels below it
					if (folders.Count == 0)
						continue;

					var token = loadCts.Token;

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

					// The depth went down while the level loaded: its folders then stay collapsed
					if (level < requestedDepth)
						tree.ExpandLoadedFolders(level);
					Redraw();
				}
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
			finally
			{
				// A newer session started a load of its own in the meantime: that one owns the flag
				if (loadingSession == session)
					isLoadingLevels = false;
			}
		}

		/// <summary>
		/// Expands every loaded folder up to the depth setting and loads the levels below it that are missing.
		/// </summary>
		internal async Task ExpandAllAsync()
		{
			var tree = Tree;

			if (tree is null)
				return;

			var depth = LayoutSettingsService.MindMapInitialDepth;

			// Level by level from the root: a level is visible only once the one above it is expanded.
			// Starting at 1 opens a root that a depth of 1 collapsed.
			for (var level = 1; level < depth; level++)
				tree.ExpandLoadedFolders(level);

			Redraw();
			await LoadLevelsAsync(depth);
		}

		/// <summary>
		/// Expands a folder in place, loading it first when it is not loaded yet. A folder that is loaded
		/// and expanded collapses. A folder that is loading, or that cannot expand because it is at the
		/// level limit, is left alone.
		/// </summary>
		internal async Task ToggleNodeAsync(MindMapNode node)
		{
			var tree = Tree;

			// A folder that is loading answers a second click with nothing. One at the level limit has no
			// handle, but reading it would still create a level of nodes that is never drawn
			if (tree is null || !node.CanExpand || node.IsLoading)
				return;

			if (node.IsLoaded)
			{
				tree.Toggle(node);
				Redraw();
				return;
			}

			var shellViewModel = ParentShellPageInstance?.GetRequiredShellViewModel();

			if (shellViewModel is null)
				return;

			var token = loadCts.Token;
			var session = generation;

			// A shortcut is entered through its target; a missing one reads as an empty folder
			var path = (node.Item as IShortcutItem)?.TargetPath is { Length: > 0 } target ? target : node.Path;

			tree.BeginLoad(node);
			Redraw();

			try
			{
				var items = await shellViewModel.ListFolderItemsAsync(path, token);

				// The session moved on while the folder was read: the result belongs to a map that is gone
				if (token.IsCancellationRequested || session != generation)
					return;

				tree.SetChildren(node, OrderChildren(items));
				tree.ExpandAfterLoad(node);
				Redraw();
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
		}

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		private async void ToggleHandle_Click(object sender, RoutedEventArgs e)
		{
			// The rows move as soon as the node toggles
			inPlaceClickTicks = Environment.TickCount64;

			var tree = Tree;

			if ((sender as FrameworkElement)?.DataContext is ListedItem item && tree?.Find(item) is { } node)
				await ToggleNodeAsync(node);
		}

		// A tap on the handle is not one on the row, which would open the folder
		private void ToggleHandle_Tapped(object sender, TappedRoutedEventArgs e)
			=> e.Handled = true;

		private void ToggleHandle_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
			=> e.Handled = true;

		private void Chip_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
			=> e.Handled = true;

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		private void Chip_Tapped(object sender, TappedRoutedEventArgs e)
		{
			// A tap on the chip is not one on the row, which would open the folder
			e.Handled = true;

			var tree = Tree;

			if ((sender as FrameworkElement)?.DataContext is ListedItem item && tree?.Find(item) is { } node)
			{
				// The rows move as soon as the withheld files appear
				inPlaceClickTicks = Environment.TickCount64;

				tree.ShowAllFiles(node);
				Redraw();
			}
		}

		// Whether a click on the handle or the chip moved the rows a moment ago
		private bool IsWithinInPlaceClickGuard
			=> inPlaceClickTicks != 0 && Environment.TickCount64 - inPlaceClickTicks < InPlaceClickGuardMilliseconds;

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(Rectangle))]
		[DynamicWindowsRuntimeCast(typeof(CheckBox))]
		[DynamicWindowsRuntimeCast(typeof(TextBlock))]
		private async void FileList_ItemTapped(object sender, TappedRoutedEventArgs e)
		{
			// A tap right behind one on the handle or the chip landed on whatever moved under the pointer
			if (IsWithinInPlaceClickGuard)
				return;

			var clickedItem = e.OriginalSource as FrameworkElement;
			var ctrlPressed = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
			var shiftPressed = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

			var item = (e.OriginalSource as FrameworkElement)?.DataContext as ListedItem;
			if (item is null)
			{
				// Clear selection when clicking empty area via touch
				// https://github.com/files-community/Files/issues/15051
				if (e.PointerDeviceType == PointerDeviceType.Touch)
					ItemManipulationModel.ClearSelection();

				return;
			}

			// Skip code if the control or shift key is pressed or if the user is using multiselect
			if (ctrlPressed ||
				shiftPressed ||
				clickedItem is Rectangle ||
				clickedItem?.FindAscendantOrSelf<CheckBox>() is not null)
			{
				e.Handled = true;
				return;
			}

			// The root is the folder that is open: it neither opens again nor starts a rename. A rename
			// that is under way still ends on a tap on it, as it does on any other row
			if (IsRoot(item))
			{
				if (GetRenameTextBox() is { } rootBox)
					await CommitRenameAsync(rootBox);

				return;
			}

			// Check if the setting to open items with a single click is turned on
			if ((item.PrimaryItemAttribute is StorageItemTypes.File && UserSettingsService.FoldersSettingsService.OpenFilesWithSingleClick.ShouldOpenWithSingleClick(e.PointerDeviceType)) ||
				(item.PrimaryItemAttribute is StorageItemTypes.Folder && UserSettingsService.FoldersSettingsService.OpenFoldersWithSingleClick.ShouldOpenWithSingleClick(e.PointerDeviceType)))
			{
				ResetRenameDoubleClick();
				await OpenItemOrMindMapAsync(item);
			}
			else
			{
				if (IsWithinRenameDoubleClickWindow && item == RenamingItem)
				{
					// A tap this soon after the tap that started renaming is the second click of a double click
					CancelRenameOnDoubleClick(item);
					ResetRenameDoubleClick();
					await OpenItemOrMindMapAsync(item);
				}
				else if (clickedItem is TextBlock textBlock && textBlock.Name == "ItemName")
				{
					CheckRenameDoubleClick(textBlock.DataContext);
				}
				else if (GetRenameTextBox() is { } textBox)
				{
					// The rename usually ends when the box loses the focus on the press; a tap that
					// still finds it open ends it here
					await CommitRenameAsync(textBox);
				}
			}
		}

		// The rename box while a rename is under way, or null
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		[DynamicWindowsRuntimeCast(typeof(TextBox))]
		private TextBox? GetRenameTextBox()
			=> IsRenamingItem && FileList.ContainerFromItem(RenamingItem) is ListViewItem listViewItem
				? listViewItem.FindDescendant("ListViewTextBoxItemName") as TextBox
				: null;

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		private async void FileList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			// A tap right behind one on the handle or the chip landed on whatever moved under the pointer
			if (IsWithinInPlaceClickGuard)
				return;

			var item = (e.OriginalSource as FrameworkElement)?.DataContext as ListedItem;

			// The root is the folder that is open: entering it again would only reload the map
			if (IsRoot(item))
				return;

			CancelRenameOnDoubleClick(item);

			// Skip opening selected items if the double tap doesn't capture an item
			if (item is not null &&
				((item.PrimaryItemAttribute == StorageItemTypes.File && !UserSettingsService.FoldersSettingsService.OpenFilesWithSingleClick.ShouldOpenWithSingleClick(e.PointerDeviceType)) ||
				 (item.PrimaryItemAttribute == StorageItemTypes.Folder && !UserSettingsService.FoldersSettingsService.OpenFoldersWithSingleClick.ShouldOpenWithSingleClick(e.PointerDeviceType))))
				await OpenItemOrMindMapAsync(item);
			else if (item is null && UserSettingsService.FoldersSettingsService.DoubleClickToGoUp)
				await Commands.NavigateUp.ExecuteAsync();

			ResetRenameDoubleClick();
		}

		// The root stands for the folder that is open
		private bool IsRoot(ListedItem? item)
			=> item is not null && Tree is { } tree && tree.Find(item) == tree.Root;

		// A tap opens an item the way TryOpenInMindMap decides: into the map, or the way every layout opens it
		private async Task OpenItemOrMindMapAsync(ListedItem item)
		{
			if (!TryOpenInMindMap(item))
				await Commands.OpenItem.ExecuteAsync();
		}

		/// <summary>
		/// Opens the item as a mind map when it is a real folder of the map and returns whether it did.
		/// The root is left out, and so is every folder while folders open in new tabs: the general way
		/// of opening keeps no layout but honors that preference.
		/// </summary>
		internal bool TryOpenInMindMap(ListedItem item)
		{
			if (Tree?.Find(item) is not { IsRealDirectory: true } || IsRoot(item) || UserSettingsService.FoldersSettingsService.OpenFoldersInNewTab)
				return false;

			OpenInMindMap(item);
			return true;
		}

		private void OpenInMindMap(ListedItem item)
		{
			// The layout override travels with the navigation arguments: Back and Forward replay it,
			// but it is not written into the layout preference of the folder
			ParentShellPageInstance?.NavigateToPath(item.ItemPath, typeof(MindMapLayoutPage), new NavigationArguments
			{
				NavPathParam = item.ItemPath,
				AssociatedTabInstance = ParentShellPageInstance,
				ViewOverrides = new DirectoryViewOverrides { LayoutMode = FolderLayoutModes.MindMapView },
			});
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

			var tree = Tree;

			if (tree is null || args.Item is not ListedItem item || tree.Find(item) is not { } node)
			{
				// A row the tree does not know must not keep the menu of the row before it
				container.ContextFlyout = null;
				return;
			}

			// The root stands for the folder that is open, so it never gets the item menu. A reused
			// container keeps the flyout it was given, so every row gets its flyout on every pairing
			container.ContextFlyout = node == tree.Root ? null : ItemContextMenuFlyout;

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
