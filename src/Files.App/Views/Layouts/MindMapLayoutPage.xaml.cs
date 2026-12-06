// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Runtime.CompilerServices;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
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

		// The depth the levels are loaded to. A change that arrives while a load runs is read whenever a folder arrives.
		private int requestedDepth;
		private bool isLoadingLevels;
		private int loadingSession;

		// How many folders are listed at the same time, and how often the map redraws while they arrive
		private const int MaxFolderLoadsAtOnce = 8;
		private const double FillInRedrawIntervalMilliseconds = 120;

		// A click on the handle or the chip moves the rows at once, so a second click that comes fast
		// lands on another node: the list ignores taps for this long after such a click
		private const long InPlaceClickGuardMilliseconds = 500;
		private long inPlaceClickTicks;

		// How opaque a drawn node is while the search leaves it out
		private const double DimmedNodeOpacity = 0.4;

		// The panel whose layout the edge layer follows
		private MindMapPanel? connectedPanel;

		// Moves the edge layer with the scroll viewer
		private readonly TranslateTransform connectorTransform = new();

		// Where the map's own origin lies in the view when nothing is scrolled
		private Point mapOrigin;

		// The elements of a row's template, by the row that shows it
		private readonly ConditionalWeakTable<DependencyObject, RowElements> rowElements = new();

		private bool isRemovingRootFromSelection;
		private bool redrawPending;

		// The search of the toolbar's box: what it looks for, the nodes that match and the drawn ones that do not
		private string searchQuery = string.Empty;
		private IReadOnlyList<MindMapNode> searchHits = [];
		private HashSet<MindMapNode> dimmed = [];

		// The rows the list shows, in the order of the tree's visible nodes. The list is told what
		// changed in them instead of being given a new source, which would rebuild every row.
		private readonly ObservableCollection<ListedItem> rows = [];

		// The sizes of the current zoom step, read once per redraw and not once per row
		private MindMapZoomMetrics zoomMetrics = MindMapZoomMetrics.Get(MindMapZoomMetrics.DefaultLevel);

		// The rows whose icons and properties were asked for: a redraw must not ask for them again
		private readonly HashSet<ListedItem> requestedRowLoads = new(ReferenceEqualityComparer.Instance);

		private readonly Brush rootBackgroundBrush;
		private readonly Brush rootForegroundBrush;
		private readonly Brush textBrush;
		private readonly Brush folderBackgroundBrush;
		private readonly Brush folderBorderBrush;
		private readonly Brush connectorBrush;
		private readonly Brush transparentBrush;

		// One color per top-level branch, taken in turn
		private static readonly SolidColorBrush[] BranchBrushes =
		[
			new("#0078D4".ToColor()),
			new("#C239B8".ToColor()),
			new("#038387".ToColor()),
			new("#CA5010".ToColor()),
			new("#8764B8".ToColor()),
			new("#107C10".ToColor()),
			new("#D13438".ToColor()),
			new("#498205".ToColor()),
		];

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
			if (!isRemovingRootFromSelection && rootItem is not null && e.AddedItems.Contains(rootItem))
			{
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

			// The line from the root down to the selected node follows the selection
			if (!isRemovingRootFromSelection)
			{
				RefreshPathVisuals();
				RedrawConnectors();
			}
		}

		// The nodes on the way down from the root to the selected node, that node included, as at the last selection change
		private HashSet<MindMapNode> highlightedPath = [];

		// Moves the highlighted line to the selected node. Only the rows that left the way or joined
		// it are drawn again: the panel draws every row it has ever made, which is all of them.
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private void RefreshPathVisuals()
		{
			var tree = Tree;

			if (tree is null)
				return;

			// The root's own line does not exist, so the way stops below it
			var path = new HashSet<MindMapNode>();

			for (var current = GetSelectedNode(tree); current is not null && current != tree.Root; current = current.Parent)
				path.Add(current);

			foreach (var node in highlightedPath)
			{
				if (!path.Contains(node))
					ApplyNodeVisual(node);
			}

			foreach (var node in path)
			{
				if (!highlightedPath.Contains(node))
					ApplyNodeVisual(node);
			}

			highlightedPath = path;
		}

		// Draws the row of the node again for the node the tree holds its item by now: the map may
		// have been loaded again since the node was noted. A row that is not drawn is skipped
		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		private void ApplyNodeVisual(MindMapNode node)
		{
			if (Tree is { } tree && tree.Find(node.Item) is { } current &&
				FileList.ContainerFromItem(current.Item) is ListViewItem container)
			{
				ApplyNodeVisual(container, current);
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
			FileList.LayoutUpdated -= FileList_LayoutUpdated;

			if (connectedPanel is not null)
			{
				connectedPanel.LayoutChanged -= OnPanelLayoutChanged;
				connectedPanel.RowPaired -= OnRowPaired;
			}

			if (ContentScroller is { } scroller)
			{
				scroller.ViewChanged -= OnScrollerViewChanged;
				scroller.SizeChanged -= OnScrollerSizeChanged;
			}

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

			if (ContentScroller is { } scroller)
			{
				// The edge layer lies where the scroll viewer shows the map and moves with it
				ConnectorLayer.RenderTransform = connectorTransform;
				scroller.ViewChanged -= OnScrollerViewChanged;
				scroller.ViewChanged += OnScrollerViewChanged;
				scroller.SizeChanged -= OnScrollerSizeChanged;
				scroller.SizeChanged += OnScrollerSizeChanged;
				SyncConnectorLayer();
			}

			// Every redraw before this one found no panel to draw on
			Redraw();

			// The panel is made by the list's first layout pass, which can still be ahead: the map is
			// drawn when that pass has run. Hooked once, however often the list is loaded again
			if (FileList.ItemsPanelRoot is null)
			{
				FileList.LayoutUpdated -= FileList_LayoutUpdated;
				FileList.LayoutUpdated += FileList_LayoutUpdated;
			}
		}

		private void FileList_LayoutUpdated(object? sender, object e)
		{
			if (FileList.ItemsPanelRoot is null)
				return;

			FileList.LayoutUpdated -= FileList_LayoutUpdated;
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
					_ = LogFailureAsync(ExpandAllAsync());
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

			// The rows of the map before this one are gone with the tree
			requestedRowLoads.Clear();

			// The depth setting holds on entering the view
			tree.CollapseDeeperThan(LayoutSettingsService.MindMapInitialDepth);

			Redraw();
			_ = LogFailureAsync(LoadLevelsAsync(LayoutSettingsService.MindMapInitialDepth));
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

			// The load that runs in this session reads the requested depth whenever a folder arrives, so a
			// request that comes meanwhile only moves its target. A load of an earlier session holds no new one up.
			if (isLoadingLevels && loadingSession == generation)
				return;

			isLoadingLevels = true;
			var session = generation;
			loadingSession = session;
			var token = loadCts.Token;

			// A listing that is still in flight when this method returns must still be able to release the gate
			var gate = new SemaphoreSlim(MaxFolderLoadsAtOnce, MaxFolderLoadsAtOnce);
			var startedPerLevel = new Dictionary<int, int>();
			var loads = new List<Task>();
			var stopped = false;

			// The folders that arrived since the last redraw are drawn by this timer, a few times a second
			Microsoft.UI.Dispatching.DispatcherQueueTimer timer = null!;
			var dirty = false;

			try
			{
				timer = DispatcherQueue.CreateTimer();
				timer.Interval = TimeSpan.FromMilliseconds(FillInRedrawIntervalMilliseconds);

				timer.Tick += (sender, args) =>
				{
					if (!dirty)
						return;

					dirty = false;

					if (!stopped && !token.IsCancellationRequested && session == generation && Tree == tree)
						Redraw();
				};

				void StartLevel(int level)
				{
					// The folders of the last level are boundary nodes: their children are not loaded
					if (stopped || level >= requestedDepth)
						return;

					var budget = MindMapTree.MaxAutoLoadPerLevel - startedPerLevel.GetValueOrDefault(level);

					if (budget <= 0)
						return;

					foreach (var folder in tree.GetFoldersToLoad(level).Take(budget))
					{
						startedPerLevel[level] = startedPerLevel.GetValueOrDefault(level) + 1;
						tree.BeginLoad(folder);
						loads.Add(LoadAsync(folder));
					}
				}

				async Task LoadAsync(MindMapNode folder)
				{
					await gate.WaitAsync(token);

					List<ListedItem> items;

					try
					{
						// A folder without a path cannot be enumerated; it stays as empty as an unreadable one
						items = string.IsNullOrEmpty(folder.Path)
							? []
							: await shellViewModel.ListFolderItemsAsync(folder.Path, token);
					}
					finally
					{
						gate.Release();
					}

					// The tree is only touched back on the UI thread
					await DispatcherQueue.EnqueueAsync(() => Attach(folder, items));
				}

				void Attach(MindMapNode folder, List<ListedItem> items)
				{
					if (stopped || token.IsCancellationRequested || session != generation || Tree != tree)
						return;

					// A folder that was listed by hand in the meantime keeps what it shows now
					if (!folder.IsLoaded)
					{
						// The depth went down while the folder loaded: it then stays collapsed
						tree.SetChildren(folder, OrderChildren(items), expand: folder.Level < requestedDepth);
					}

					// The folders below it are listed next: a slow folder holds back its own branch only
					StartLevel(folder.Level + 1);

					if (dirty)
						return;

					dirty = true;
					timer.Start();
				}

				// The folders that are drawn already and still need loading
				for (var level = 2; level < requestedDepth; level++)
					StartLevel(level);

				Redraw();

				// Every folder that arrives may start the folders below it: wait until none is started any more
				while (loads.Count > 0)
				{
					var batch = loads.ToArray();
					loads.Clear();

					await Task.WhenAll(batch);

					// The depth may have gone up, or a folder may have been opened by hand, while the batch was
					// listed: what is drawn now and still needs loading goes next
					for (var level = 2; level < requestedDepth; level++)
						StartLevel(level);
				}

				if (token.IsCancellationRequested || session != generation || Tree != tree)
					return;

				Redraw();
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
			finally
			{
				// What a listing that is still in flight brings is not drawn any more
				stopped = true;
				timer?.Stop();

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
		/// Collapses every folder below the root and keeps what is loaded. The map then scrolls back to its top-left corner.
		/// A search that is under way keeps no branch open: Enter reveals the hit it goes to.
		/// </summary>
		internal void CollapseAll()
		{
			if (Tree is not { } tree)
				return;

			tree.CollapseAll();
			Redraw();
			ScrollToRoot();
		}

		/// <summary>
		/// Scrolls the map back to its top-left corner, where the root is.
		/// </summary>
		internal void ScrollToRoot()
			=> ContentScroller?.ChangeView(0, 0, null, true);

		/// <summary>
		/// The text the map is searched for, or an empty string while it is not.
		/// </summary>
		internal string SearchQuery => searchQuery;

		/// <summary>
		/// Searches the drawn map for the query and redraws it. The nodes whose name holds the query
		/// stay as they are and the other drawn nodes are dimmed, all of them when nothing matches.
		/// A hit below a collapsed folder is revealed for the new query; the folders fold freely afterwards.
		/// </summary>
		internal void SetSearch(string? query)
		{
			searchQuery = query?.Trim() ?? string.Empty;

			if (Tree is { } tree)
				tree.Reveal(tree.FindAll(searchQuery));

			Redraw();
		}

		/// <summary>
		/// Selects the hit after or before the selected one, going round at the ends, and scrolls it
		/// into view. The focus stays where it is, so the search box keeps receiving the keys.
		/// A hit below a folder folded since the query came is revealed first.
		/// </summary>
		internal void NextSearchHit(bool backward)
		{
			var tree = Tree;

			if (tree is null || searchHits.Count == 0)
				return;

			var count = searchHits.Count;

			// Without a selected hit the way starts before the first one, or after the last one when going back
			var current = SelectedItem is { } item ? IndexOfHit(tree.Find(item)) : -1;
			var start = current >= 0 ? current : backward ? 0 : -1;

			for (var step = 1; step <= count; step++)
			{
				var hit = searchHits[((start + (backward ? -step : step)) % count + count) % count];

				// The root is never selected, so it is not a stop on the way
				if (hit == tree.Root)
					continue;

				// Revealing rebuilds the rows: they get their places at the next layout pass, which
				// has to finish before the hit can be scrolled to
				if (tree.Reveal([hit]))
				{
					Redraw();
					FileList.UpdateLayout();
				}

				ItemManipulationModel.SetSelectedItem(hit.Item);
				ItemManipulationModel.ScrollIntoView(hit.Item);
				return;
			}
		}

		// The node's place among the hits, or -1 when it is not one of them
		private int IndexOfHit(MindMapNode? node)
		{
			for (var i = 0; i < searchHits.Count; i++)
			{
				if (searchHits[i] == node)
					return i;
			}

			return -1;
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

				tree.SetChildren(node, OrderChildren(items), expand: true);
				Redraw();
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
		}

		/// <summary>
		/// Lists the folders at the given paths again and hangs their children back onto the tree. A
		/// child that is still there keeps its node, with what it has loaded and whether it is
		/// expanded. The map is redrawn once at the end, when a folder changed.
		/// The root is left out: the shell lists it. A folder that is not loaded or still loading
		/// keeps what it shows, and a folder whose listing cannot be read comes out the way the map
		/// shows every folder it cannot read: empty.
		/// </summary>
		internal async Task RefreshFoldersAsync(IReadOnlyCollection<string> folderPaths)
		{
			var tree = Tree;
			var shellViewModel = ParentShellPageInstance?.GetRequiredShellViewModel();

			if (tree is null || shellViewModel is null)
				return;

			var session = generation;
			var token = loadCts.Token;
			var changed = false;

			try
			{
				foreach (var path in folderPaths.Distinct(StringComparer.OrdinalIgnoreCase))
				{
					// Nothing is listed for a folder that cannot take the result
					if (tree.FindFolder(path) is not { IsLoading: false } folder || folder == tree.Root)
						continue;

					var items = await shellViewModel.ListFolderItemsAsync(path, token);

					// The map was loaded again or left while the folder was listed: the listing belongs to a map that is gone
					if (token.IsCancellationRequested || session != generation)
						return;

					// Looked up again: the tree is touched with a folder it holds right now and nothing else
					if (tree.FindFolder(path) is not { IsLoading: false } current || current == tree.Root)
						continue;

					if (tree.RefreshChildren(current, OrderChildren(items)))
						changed = true;
				}
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the listing
				return;
			}

			if (changed)
				Redraw();
		}

		/// <summary>
		/// Lists the folders again that hold the given items, the root not counted: the shell lists it.
		/// </summary>
		internal Task RefreshParentsOfAsync(IReadOnlyCollection<ListedItem> items)
		{
			var tree = Tree;

			return tree is null ? Task.CompletedTask : RefreshFoldersAsync(ParentFolderPaths(tree, items));
		}

		/// <summary>
		/// Lists the folders again that an operation on the selection touches: the ones that hold the
		/// selected items and the selected folders themselves, which is where a paste goes.
		/// </summary>
		internal Task RefreshSelectionAsync()
		{
			var tree = Tree;

			if (tree is null)
				return Task.CompletedTask;

			var selectedItems = SelectedItems;
			var folders = selectedItems
				.Select(item => tree.Find(item))
				.OfType<MindMapNode>()
				.Where(node => node.IsFolder)
				.Select(node => node.Path);

			return RefreshFoldersAsync([.. ParentFolderPaths(tree, selectedItems), .. folders]);
		}

		// The folders that hold the items, the root not counted
		private static List<string> ParentFolderPaths(MindMapTree tree, IEnumerable<ListedItem> items)
			=> items
				.Select(item => tree.Find(item)?.Parent)
				.OfType<MindMapNode>()
				.Where(folder => folder != tree.Root)
				.Select(folder => folder.Path)
				.ToList();

		// A load that is started and not awaited. What fails in it goes to the log instead of
		// staying unseen on the discarded task; a cancelled load is the page moving on, not a failure
		private static async Task LogFailureAsync(Task load)
		{
			try
			{
				await load;
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Mind map load failed");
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

				// A folded folder draws no file at all, so the chip opens it as well
				if (node.IsLoaded && !node.IsExpanded)
					tree.ExpandAfterLoad(node);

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

		protected override void FileList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
		{
			// The root is given to no command, a drag included
			if (Tree?.Root.Item is { } root && e.Items.Contains(root))
			{
				e.Cancel = true;
				return;
			}

			base.FileList_DragItemsStarting(sender, e);
		}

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

			// The edge layer follows the layout of this panel, which is the one the list made for this page
			if (!ReferenceEquals(panel, connectedPanel))
			{
				if (connectedPanel is not null)
					connectedPanel.LayoutChanged -= OnPanelLayoutChanged;

				connectedPanel = panel;
				panel.LayoutChanged += OnPanelLayoutChanged;
				panel.RowPaired += OnRowPaired;
			}

			// The hits only say which drawn nodes a query dims: the map stays folded as the user left it
			searchHits = tree.FindAll(searchQuery);

			// Nothing is dimmed without a query; a query without a single hit dims everything that is drawn
			dimmed = [];

			if (searchQuery.Length > 0)
			{
				var hits = searchHits.ToHashSet();
				dimmed = tree.Visible.Where(node => !hits.Contains(node)).ToHashSet();
			}

			panel.Tree = tree;
			zoomMetrics = MindMapZoomMetrics.Get(LayoutSettingsService.MindMapZoomLevel);
			panel.Zoom = zoomMetrics;
			panel.RootAtTop = true;

			var items = tree.Visible.Select(node => node.Item).ToList();

			if (!ReferenceEquals(FileList.ItemsSource, rows))
			{
				FileList.ItemsSource = rows;
				ApplyRows(items);
			}
			// The rows can stay when they still show the same nodes, which is the case when handles
			// started spinning or the zoom changed: touching the list would queue every icon again for nothing
			else if (!ApplyRows(items))
			{
				RefreshRowVisuals();
				RedrawConnectors();
				UpdateItemCount();
				return;
			}

			// The containers of the new rows are made by the layout, and their templates with them: run it now, so the rows are styled right away
			FileList.UpdateLayout();
			RefreshRowVisuals();
			RedrawConnectors();

			UpdateItemCount();
		}

		// Makes the rows show the given items in the given order and returns whether any row changed.
		// The list is told only what changed: what both orders have at their start and at their end
		// stays, and the middle is replaced. A new source would rebuild every row, which is what
		// makes one folder opening take seconds on a map of hundreds of nodes.
		private bool ApplyRows(List<ListedItem> items)
		{
			var start = 0;
			while (start < rows.Count && start < items.Count && ReferenceEquals(rows[start], items[start]))
				start++;

			var end = 0;
			while (end < rows.Count - start && end < items.Count - start &&
				ReferenceEquals(rows[rows.Count - 1 - end], items[items.Count - 1 - end]))
				end++;

			if (start == rows.Count && start == items.Count)
				return false;

			for (var i = rows.Count - end - 1; i >= start; i--)
				rows.RemoveAt(i);

			for (var i = start; i < items.Count - end; i++)
				rows.Insert(i, items[i]);

			return true;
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

			EnqueueRowLoads();
		}

		// Asks for the icons and properties of the drawn rows that lack them. Every layout does this
		// for its rows; the map asks as well, so a row of a deeper level is never left without.
		private void EnqueueRowLoads()
		{
			if (ParentShellPageInstance?.ShellViewModel is not { } shellViewModel || Tree is not { } tree)
				return;

			foreach (var node in tree.Visible)
			{
				var item = node.Item;

				// A redraw comes again while a row still waits for its properties: asked for once is enough
				if (item.ItemPropertiesInitialized || !requestedRowLoads.Add(item))
					continue;

				// Queued, never started here: loading reaches across processes
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
				{
					_ = SafetyExtensions.IgnoreExceptions(async () =>
					{
						if (ParentShellPageInstance?.ShellViewModel != shellViewModel || Tree?.Find(item) is null)
							return;

						try
						{
							await shellViewModel.LoadExtendedItemPropertiesAsync(item);
						}
						catch
						{
							// The next redraw asks again for a row that could not be loaded
							requestedRowLoads.Remove(item);
							throw;
						}
					}, App.Logger);
				});
			}
		}

		// The status bar counts the nodes that are drawn, the root not included
		private void UpdateItemCount()
		{
			var visibleNodeCount = VisibleNodeCount;
			StatusBarViewModel.DirectoryItemCount = $"{visibleNodeCount} {Strings.Items.GetLocalizedFormatResource(visibleNodeCount)}";

			// The base class reads the collection view for this, which the rows of the map do not come from
			ParentShellPageInstance?.ToolbarViewModel.HasItem = Tree?.Root.Children is { Count: > 0 };
		}

		[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
		// Whether the node lies on the way down from the root to the selected node, the selected node included
		private bool IsOnPathToSelected(MindMapTree tree, MindMapNode node)
		{
			var selected = SelectedItem is { } item ? tree.Find(item) : null;

			for (var current = selected; current is not null && current != tree.Root; current = current.Parent)
			{
				if (current == node)
					return true;
			}

			return false;
		}

		// Reads the node and styles the elements of the row that shows it
		private void ApplyNodeVisual(ListViewItem container, MindMapNode node)
		{
			// The template is applied after the container is paired: Redraw styles the rows once the layout has run
			if (container.ContentTemplateRoot is not Grid root)
				return;

			var tree = Tree;
			var isRoot = node == tree?.Root;
			var isFolder = node.IsFolder;
			var zoom = zoomMetrics;

			var border = isFolder ? folderBorderBrush : transparentBrush;

			if (tree is not null && LayoutSettingsService.MindMapBranchColors && !isRoot)
				border = isFolder ? BranchBrushes[tree.GetBranchIndex(node) % BranchBrushes.Length] : transparentBrush;

			var elements = RowElementsOf(container, root);
			var nameFontSize = zoom.FontSize + (isRoot ? 1 : 0);
			var showChip = node.HiddenFileCount > 0 && !node.IsExpanded;
			var style = new RowStyle(
				isRoot, isFolder, border, dimmed.Contains(node), nameFontSize, zoom.IconSize,
				showChip, node.HiddenFileCount, node.IsExpandable, node.IsLoading, node.IsExpanded, node.IsLoaded, node.Level);

			// A redraw walks every row: only a row that looks different is touched, which keeps the rows
			// the map did not change out of the next layout pass
			if (elements.Style == style)
				return;

			// The width of a row is made of a part of its look: the panel measures it again when that
			// part changed, which dimming a row or recoloring a branch does not
			if (elements.Style is not { } previous || !previous.HasTheSameWidthAs(style))
				MapPanel?.InvalidateNaturalWidth(container);

			elements.Style = style;

			root.Opacity = dimmed.Contains(node) ? DimmedNodeOpacity : 1d;

			if (elements.Card is { } card)
			{
				card.Background = isRoot ? rootBackgroundBrush : isFolder ? folderBackgroundBrush : transparentBrush;
				card.BorderBrush = border;
			}

			if (elements.Name is { } name)
			{
				name.FontWeight = isRoot ? FontWeights.Bold : isFolder ? FontWeights.SemiBold : FontWeights.Normal;
				name.FontSize = nameFontSize;
				name.Foreground = isRoot ? rootForegroundBrush : textBrush;
			}

			if (elements.RenameBox is { } renameBox)
				renameBox.FontSize = nameFontSize;

			if (elements.IconBox is { } iconBox)
			{
				iconBox.Width = zoom.IconSize;
				iconBox.Height = zoom.IconSize;
			}

			if (elements.Chip is { } chip)
			{
				chip.Visibility = showChip ? Visibility.Visible : Visibility.Collapsed;

				// A tooltip is made again for every row that is styled: it is only set when its text changed
				var chipTip = showChip ? Strings.MindMapMoreFiles.GetLocalizedFormatResource(node.HiddenFileCount) : null;

				if (elements.ChipTip != chipTip)
				{
					ToolTipService.SetToolTip(chip, chipTip);
					elements.ChipTip = chipTip;
				}
			}

			if (elements.ChipText is { } chipText)
				chipText.Text = showChip ? $"+{node.HiddenFileCount}" : string.Empty;

			if (elements.Handle is { } handle)
			{
				handle.Visibility = node.IsExpandable ? Visibility.Visible : Visibility.Collapsed;

				var handleTip = !node.IsLoaded
					? Strings.MindMapOpenNextLevel.GetLocalizedFormatResource(node.Level + 1)
					: node.IsExpanded ? Strings.MindMapCollapse.GetLocalizedResource() : Strings.MindMapExpand.GetLocalizedResource();

				if (elements.HandleTip != handleTip)
				{
					ToolTipService.SetToolTip(handle, handleTip);
					elements.HandleTip = handleTip;
				}
			}

			// The ring is made for the rows that are loading and taken away from them again: a ring in
			// every row of a large map costs more than the few rows that ever show one
			if (node.IsLoading && elements.HandleBusy is null)
				elements.HandleBusy = AddBusyRing(elements.HandleGlyphs?.Parent as Grid);
			else if (!node.IsLoading && elements.HandleBusy is { } done)
			{
				(done.Parent as Grid)?.Children.Remove(done);
				elements.HandleBusy = null;
			}

			// The chevron points right on a closed node and down on an open one; a node that is loading shows a ring instead
			if (elements.HandleGlyphs is { } glyphs)
				glyphs.Visibility = node.IsLoading ? Visibility.Collapsed : Visibility.Visible;

			if (elements.HandleGlyph is { } glyph)
				glyph.Visibility = node.IsExpanded ? Visibility.Collapsed : Visibility.Visible;

			if (elements.HandleGlyphOpen is { } glyphOpen)
				glyphOpen.Visibility = node.IsExpanded ? Visibility.Visible : Visibility.Collapsed;

			if (elements.HandleBusy is { } busy)
			{
				busy.IsActive = node.IsLoading;
				busy.Visibility = node.IsLoading ? Visibility.Visible : Visibility.Collapsed;
			}
		}

		// The elements of a row's template that the page styles, looked up once for the template the row has
		private RowElements RowElementsOf(ListViewItem container, Grid root)
		{
			if (rowElements.TryGetValue(container, out var elements) && ReferenceEquals(elements.Root, root))
				return elements;

			elements = new RowElements(root);
			rowElements.Remove(container);
			rowElements.Add(container, elements);
			return elements;
		}

		// Draws the edges of the layout behind the rows, in the coordinates of the map
		private void RedrawConnectors()
		{
			if (ConnectorLayer is null)
				return;

			ConnectorLayer.Children.Clear();

			if (FileList.ItemsPanelRoot is not MindMapPanel { LayoutResult: { } layout } || Tree is not { } tree)
				return;

			mapOrigin = MapOrigin();
			SyncConnectorLayer();

			// One path per brush and not one per edge: a map of hundreds of nodes then holds a handful
			// of shapes, which is what it costs to make them and to draw them again
			var figuresByBrush = new Dictionary<Brush, PathFigureCollection>();

			foreach (var edge in layout.Edges)
			{
				var brush = ConnectorBrushOf(tree, edge.Child);

				if (!figuresByBrush.TryGetValue(brush, out var figures))
				{
					figures = new PathFigureCollection();
					figuresByBrush[brush] = figures;
				}

				var middleX = (edge.X1 + edge.X2) / 2;
				figures.Add(new PathFigure
				{
					StartPoint = new Point(edge.X1, edge.Y1),
					Segments = [new BezierSegment { Point1 = new Point(middleX, edge.Y1), Point2 = new Point(middleX, edge.Y2), Point3 = new Point(edge.X2, edge.Y2) }],
				});
			}

			foreach (var (brush, figures) in figuresByBrush)
			{
				ConnectorLayer.Children.Add(new Path
				{
					Data = new PathGeometry { Figures = figures },
					Stroke = brush,
					StrokeThickness = 1.5,
					IsHitTestVisible = false,
				});
			}
		}

		// The map's origin in the view when nothing is scrolled, taken from where the panel that places
		// the rows lies. The panel can sit somewhere else, for one when the map is narrower than the
		// view. It is measured against the root grid, which has no transform of its own: measuring
		// against the edge layer would feed its own offset back into this value.
		private Point MapOrigin()
		{
			if (FileList.ItemsPanelRoot is not MindMapPanel panel)
				return new Point(0, 0);

			try
			{
				var point = panel.TransformToVisual(RootGrid).TransformPoint(new Point(0, 0));

				return new Point(
					point.X + (ContentScroller?.HorizontalOffset ?? 0),
					point.Y + (ContentScroller?.VerticalOffset ?? 0));
			}
			catch (InvalidOperationException)
			{
				// The panel is not in the tree yet: the edges follow with the next layout
				return new Point(0, 0);
			}
		}

		// The brush of the edge that leads to the node
		private Brush ConnectorBrushOf(MindMapTree tree, MindMapNode node)
		{
			// The line from the root down to the selected node takes the root's color, with or
			// without the colors of the branches
			if (IsOnPathToSelected(tree, node))
				return rootBackgroundBrush;

			if (!LayoutSettingsService.MindMapBranchColors)
				return connectorBrush;

			// The edge from the root keeps the root's color as well
			return node.Parent == tree.Root
				? rootBackgroundBrush
				: BranchBrushes[tree.GetBranchIndex(node) % BranchBrushes.Length];
		}

		// A row shows another item than before. A list with a custom items panel raises no
		// ContainerContentChanging, so the base class never gets to hook a row: this does what its container
		// callback does, the container events, the tooltip, the drag target and the item menu.
		private void OnRowPaired(object? sender, MindMapPanel.MindMapRowEventArgs e)
		{
			var container = e.Container;

			container.PointerPressed -= FileListItem_PointerPressed;
			container.PointerPressed += FileListItem_PointerPressed;
			container.PointerEntered -= FileListItem_PointerEntered;
			container.PointerEntered += FileListItem_PointerEntered;
			container.PointerExited -= FileListItem_PointerExited;
			container.PointerExited += FileListItem_PointerExited;
			container.Tapped -= FileListItem_Tapped;
			container.Tapped += FileListItem_Tapped;
			container.DoubleTapped -= FileListItem_DoubleTapped;
			container.DoubleTapped += FileListItem_DoubleTapped;
			container.RightTapped -= FileListItem_RightTapped;
			container.RightTapped += FileListItem_RightTapped;

			if (e.Item is not ListedItem item)
			{
				container.ContextFlyout = null;
				return;
			}

			ToolTipService.SetToolTip(container, item.ItemTooltipText);
			container.SetValue(ToolTipService.PlacementProperty, PlacementMode.Mouse);

			InitializeDrag(container, item);

			// The root stands for the folder that is open, so it never gets the item menu
			container.ContextFlyout = Tree?.Find(item) is { } node && node != Tree.Root ? ItemContextMenuFlyout : null;
		}

		// The rows were laid out again: their edges follow once the layout pass is over
		private void OnPanelLayoutChanged(object? sender, EventArgs e)
			=> DispatcherQueue.TryEnqueue(RedrawConnectors);

		// The layer shows the part of the map that the scroll viewer shows
		private void OnScrollerViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
		{
			SyncConnectorLayer();
		}

		private void SyncConnectorLayer()
		{
			if (ContentScroller is not { } scroller)
				return;

			connectorTransform.X = mapOrigin.X - scroller.HorizontalOffset;
			connectorTransform.Y = mapOrigin.Y - scroller.VerticalOffset;
		}

		private void OnScrollerSizeChanged(object sender, SizeChangedEventArgs e)
		{
			ConnectorLayer.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

			// The map may lie elsewhere in a view of another size
			RedrawConnectors();
		}

		// The named elements of the template of a row
		private sealed class RowElements(Grid root)
		{
			public Grid Root { get; } = root;
			public Border? Card { get; } = root.FindDescendant<Border>(x => x.Name == "Card");
			public Grid? IconBox { get; } = root.FindDescendant<Grid>(x => x.Name == "IconBox");
			public TextBlock? Name { get; } = root.FindDescendant<TextBlock>(x => x.Name == "ItemName");
			public TextBox? RenameBox { get; } = root.FindDescendant<TextBox>(x => x.Name == "ListViewTextBoxItemName");
			public Border? Chip { get; } = root.FindDescendant<Border>(x => x.Name == "Chip");
			public TextBlock? ChipText { get; } = root.FindDescendant<TextBlock>(x => x.Name == "ChipTextBlock");
			public Button? Handle { get; } = root.FindDescendant<Button>(x => x.Name == "ToggleHandle");
			public Grid? HandleGlyphs { get; } = root.FindDescendant<Grid>(x => x.Name == "HandleGlyphs");
			public FontIcon? HandleGlyph { get; } = root.FindDescendant<FontIcon>(x => x.Name == "HandleGlyph");
			public FontIcon? HandleGlyphOpen { get; } = root.FindDescendant<FontIcon>(x => x.Name == "HandleGlyphOpen");

			// The template carries no ring: it is made for a row that is loading and taken away again
			public ProgressRing? HandleBusy { get; set; }

			// What the row was last styled with, or null while it has not been styled yet
			public RowStyle? Style { get; set; }

			// The tooltips the row was last given
			public string? ChipTip { get; set; }
			public string? HandleTip { get; set; }
		}

		// Everything the look of a row is made of. Two rows that agree on all of it look the same.
		private readonly record struct RowStyle(
			bool IsRoot,
			bool IsFolder,
			Brush Border,
			bool Dimmed,
			double NameFontSize,
			double IconSize,
			bool ShowChip,
			int HiddenFileCount,
			bool IsExpandable,
			bool IsLoading,
			bool IsExpanded,
			bool IsLoaded,
			int Level)
		{
			// Whether a row of this look is as wide as a row of the other look
			public bool HasTheSameWidthAs(RowStyle other)
				=> IsRoot == other.IsRoot &&
					IsFolder == other.IsFolder &&
					NameFontSize == other.NameFontSize &&
					IconSize == other.IconSize &&
					ShowChip == other.ShowChip &&
					HiddenFileCount == other.HiddenFileCount &&
					IsExpandable == other.IsExpandable;
		}

		// The panel that places the rows, when the list has made it
		private MindMapPanel? MapPanel => FileList.ItemsPanelRoot as MindMapPanel;

		// The ring a row shows while its folder is being listed, made for the row that needs it
		private static ProgressRing AddBusyRing(Grid? host)
		{
			var ring = new ProgressRing { Width = 12, Height = 12, IsActive = true };

			host?.Children.Add(ring);

			return ring;
		}

		// The rename of an item below the root is not seen by the shell, which lists the root only:
		// the folder of the item is listed again by the map itself
		protected override async Task CommitRenameAsync(TextBox textBox)
		{
			var tree = Tree;
			var item = RenamingItem;

			// The folder of the renamed item when the map lists it itself
			var folder = item is not null ? tree?.Find(item)?.Parent : null;

			if (folder == tree?.Root)
				folder = null;

			// The paths the folder shows now: the item comes back from the listing under the one that is new
			var shown = folder?.Children?.Select(node => node.Path).ToList();

			await base.CommitRenameAsync(textBox);

			// The map was loaded again meanwhile, and that load shows the rename
			if (folder is null || Tree != tree)
				return;

			await RefreshFoldersAsync([folder.Path]);

			var added = folder.Children?.Where(node => shown is null || !shown.Contains(node.Path)).ToList();

			// The listing hands the item a new instance, which nothing has selected. The base class
			// may complete the name with the extension, so the item is made out by its path alone
			if (added is { Count: 1 })
				ItemManipulationModel.SetSelectedItem(added[0].Item);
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
