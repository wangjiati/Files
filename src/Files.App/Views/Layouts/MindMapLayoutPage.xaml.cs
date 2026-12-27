// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.Globalization;
using System.Text.Json;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT;

namespace Files.App.Views.Layouts
{
	/// <summary>
	/// Represents the browser page of Mind Map View
	/// </summary>
	[WinRT.GeneratedBindableCustomProperty([], [])]
	public sealed partial class MindMapLayoutPage : WebViewLayoutPage, IAiItemSource
	{
		// Fields

		// Counts the sessions: a load that belongs to an earlier one draws nothing
		private int generation;
		private CancellationTokenSource loadCts = new();

		// The depth the levels are loaded to. A change that arrives while a load runs is read whenever a folder arrives.
		private int requestedDepth;
		private bool isLoadingLevels;
		private int loadingSession;

		// Whether the load of the levels a session starts with still has to split the branches of the root again by the rows they take up
		private bool initialLevelsPending;

		// How many folders are listed at the same time, and how often the map is drawn while folders or AI lines arrive
		private const int MaxFolderLoadsAtOnce = 8;
		private const double FillInRedrawIntervalMilliseconds = 120;

		// The search of the toolbar's box: what it looks for, the nodes that match and the drawn ones that do not
		private string searchQuery = string.Empty;
		private IReadOnlyList<MindMapNode> searchHits = [];
		private HashSet<MindMapNode> dimmed = [];

		// The nodes of the map that was sent last, which the numbers of the messages refer to, and where they were put
		private IReadOnlyList<MindMapNode> sentNodes = [];
		private MindMapLayoutResult? sentLayout;

		// The structure the map was drawn in last, which tells a change of the structure where it came from
		private MindMapStructure drawnStructure;

		// Whether the script of the page said that it is ready, which nothing is told before
		private bool isPageReady;

		// The side of every branch of the root of a map that grows both ways, which a branch keeps until the root holds other children
		private readonly MindMapBranchSides branchSides = new();

		// The side of every child the root shows while the map grows both ways, true for the left, which
		// every drawing sets before it lays the tree out; null when the map grows one way
		private IReadOnlyList<bool>? leftBranches;

		// The show-more row the direction keys stopped on last. It has the focus of the keyboard but never
		// the selection, and it loses the focus when the selection changes or it is not drawn any more
		private MindMapNode? focusedMore;

		// The items of the nodes that are drawn, which a translation session follows. The session reads the
		// list on its own thread, so it is replaced as a whole and never changed in place.
		private IReadOnlyList<ListedItem> drawnItems = [];

		// The items that are drawn, each with the handler that watches it for the translation and the summary
		// lines a session writes and for the time a timeline writes on its axis; whether such a line or
		// time changed since the map was drawn; and the timer that draws the changes together
		private readonly Dictionary<ListedItem, PropertyChangedEventHandler> aiWatched = [];
		private bool aiDirty;
		private Microsoft.UI.Dispatching.DispatcherQueueTimer? aiRedrawTimer;

		// The whole message that was sent last, which the exports draw from
		private MapMessage? sentMessage;

		// The pictures of the map the page was asked for, by the number they were asked with
		private int exportId;
		private readonly Dictionary<int, TaskCompletionSource<string?>> pendingExports = [];

		// Where the map is scrolled to and how large the view is, which the page reports
		private Point viewOffset;
		private Size viewSize;

		// The node a plain click selected last, which a shift click takes its range from
		private MindMapNode? anchorNode;

		// The sizes the map is laid out at: the zoom scales what the page draws, not the layout
		private static readonly MindMapZoomMetrics zoomMetrics = MindMapZoomMetrics.Natural;

		// The width of a line at a size and in a font, which every layout asks for again
		private readonly Dictionary<(string Text, int Weight, double Size, string Family), double> nameWidths = [];

		// The icons the page has: what was asked for, and the address the page draws it from
		private readonly HashSet<string> requestedIcons = [];
		private readonly Dictionary<string, string> iconUrls = [];

		// A map that is waiting for a rename to end
		private bool redrawPending;

		// A layout switch that came with a running translation, which the map takes over once the shell
		// page names it as its content
		private bool takesOverTranslation;

		// Whether the page is navigated to, from arriving until it is left or disposed. A page that is not
		// watches no items, so a drawing or a change that comes in late takes up none again.
		private bool isNavigatedTo;

		private readonly Brush rootBackgroundBrush;
		private readonly Brush rootForegroundBrush;
		private readonly Brush textBrush;
		private readonly Brush folderBackgroundBrush;
		private readonly Brush folderBorderBrush;
		private readonly Brush connectorBrush;
		private readonly Brush backgroundBrush;
		private readonly Brush chipBackgroundBrush;
		private readonly Brush chipBorderBrush;
		private readonly Brush chipTextBrush;
		private readonly Brush handleBackgroundBrush;
		private readonly Brush handleBorderBrush;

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
		internal int VisibleNodeCount => Tree is null ? 0 : Tree.Visible.Count(node => node != Tree.Root && !node.IsMore);

		/// <summary>
		/// The text the map is searched for, or an empty string while it is not.
		/// </summary>
		internal string SearchQuery => searchQuery;

		internal bool ShowsAiLines => LayoutSettingsService.MindMapStructure is MindMapStructure.MindMap or MindMapStructure.Tree or MindMapStructure.Bracket;

		public event EventHandler? ItemsChanged;

		// Overridden members of the base class

		protected override WebView2 View => MapView;

		protected override ItemsControl ItemsControl => ItemsHost;

		protected override string AssetFolder => SystemIO.Path.Combine(AppContext.BaseDirectory, "Assets", "MindMapWeb");

		protected override string AssetHostName => "mindmap.files";

		protected override string AssetPage => "https://mindmap.files/index.html";

		protected override bool CanGetItemFromElement(object element) => false;

		protected override IEnumerable<ListedItem> SelectableItems
			=> Tree?.Visible.Where(node => node != Tree.Root && !node.IsMore).Select(node => node.Item) ?? [];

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
			backgroundBrush = GetBrush("MindMapBackgroundBrush");
			chipBackgroundBrush = GetBrush("MindMapChipBackgroundBrush");
			chipBorderBrush = GetBrush("MindMapChipBorderBrush");
			chipTextBrush = GetBrush("MindMapChipTextBrush");
			handleBackgroundBrush = GetBrush("MindMapHandleBackgroundBrush");
			handleBorderBrush = GetBrush("MindMapHandleBorderBrush");
		}

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		private Brush GetBrush(string key) => (Brush)Resources[key];

		// Methods

		protected override void OnNavigatedTo(NavigationEventArgs eventArgs)
		{
			// Set first: a web view that is ready at once draws in the base class
			isNavigatedTo = true;

			base.OnNavigatedTo(eventArgs);

			ReadPropertySettings();
			var shellPage = ParentShellPageInstance
				?? throw new InvalidOperationException("The mind map layout must be associated with a shell page.");
			var shellViewModel = shellPage.GetRequiredShellViewModel();

			shellViewModel.ItemLoadStatusChanged += ShellViewModel_ItemLoadStatusChanged;
			shellViewModel.DirectoryInfoUpdated += ShellViewModel_DirectoryInfoUpdated;
			LayoutSettingsService.PropertyChanged += LayoutSettingsService_PropertyChanged;
			shellPage.PropertyChanged += ShellPage_PropertyChanged;

			// A preset has a palette of its own for a light and for a dark app
			ActualThemeChanged += Page_ActualThemeChanged;

			// Switching layouts in place keeps the list that is already loaded
			if (eventArgs.Parameter is NavigationArguments { IsLayoutSwitch: true })
			{
				StartSession(showRoot: true);

				// The translation service takes the content page of the shell page as the source of a
				// session, and the shell page names this layout as its content only once navigation yields
				takesOverTranslation = true;
			}
		}

		protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
		{
			generation++;
			loadCts.Cancel();
			redrawPending = false;
			CancelExports();

			// The map that a translation follows is being left, so its run ends here
			StopTranslation();

			Unsubscribe();

			base.OnNavigatingFrom(e);
		}

		public override void Dispose()
		{
			// A load that is still running draws nothing: the page is going away
			generation++;
			loadCts.Cancel();
			redrawPending = false;
			CancelExports();

			StopTranslation();

			Unsubscribe();
			base.Dispose();
		}

		// Ends a translation that follows the map. A session of the details view ends on its own, and one
		// of a page that changes its folder or refreshes is ended by the service.
		private void StopTranslation()
		{
			if (ParentShellPageInstance is not { } shellPage)
				return;

			// A failure here must not keep the page from the rest of its cleanup
			try
			{
				Ioc.Default.GetRequiredService<IAiTranslationService>().Stop(shellPage);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not stop its translation.", ex);
			}
		}

		// The shell page names this layout as its content once navigation yields. A translation that ran in
		// the layout that was left goes on with the nodes the map draws; what it got already is in the cache.
		// A session that only summarizes goes on by itself: nobody asked for a translation here.
		private void ShellPage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (!takesOverTranslation
				|| e.PropertyName != nameof(IShellPage.SlimContentPage)
				|| ParentShellPageInstance is not { } shellPage
				|| !ReferenceEquals(shellPage.SlimContentPage, this))
				return;

			takesOverTranslation = false;

			try
			{
				var service = Ioc.Default.GetRequiredService<IAiTranslationService>();

				if (service.IsTranslating(shellPage))
					_ = LogFailureAsync(service.StartAsync(shellPage));
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not take over the running translation.", ex);
			}
		}

		// Unsubscribing twice is harmless: a page can be disposed without navigating away
		private void Unsubscribe()
		{
			if (ParentShellPageInstance?.ShellViewModel is { } shellViewModel)
			{
				shellViewModel.ItemLoadStatusChanged -= ShellViewModel_ItemLoadStatusChanged;
				shellViewModel.DirectoryInfoUpdated -= ShellViewModel_DirectoryInfoUpdated;
			}

			if (ParentShellPageInstance is { } shellPage)
				shellPage.PropertyChanged -= ShellPage_PropertyChanged;

			LayoutSettingsService.PropertyChanged -= LayoutSettingsService_PropertyChanged;
			ActualThemeChanged -= Page_ActualThemeChanged;

			// What the page held while it was shown is let go: the translation it was to take over, the
			// items it watched for the lines a session writes, with the timer that drew them together, and
			// the show-more row the keyboard was on
			takesOverTranslation = false;
			isNavigatedTo = false;
			StopPropertyLoads();
			focusedMore = null;

			aiRedrawTimer?.Stop();
			aiDirty = false;

			foreach (var (item, handler) in aiWatched)
				item.PropertyChanged -= handler;

			aiWatched.Clear();
		}

		private void Page_ActualThemeChanged(FrameworkElement sender, object args)
			=> RenderMap();

		protected override void OnViewReady()
		{
			// A drop goes into the folder node under the pointer, or into the open folder when there is none
			InitializeDragTarget(MapView);
			MapView.DragOver += ItemsLayout_DragOver;
			MapView.Drop += ItemsLayout_Drop;

			RenderMap();
		}

		// The item a drag is over: the node under the pointer of the map, when a drop can go into it
		protected override ListedItem? ResolveDragTarget(object sender, DragEventArgs e)
		{
			if (sender != MapView || sentLayout is null)
				return null;

			// The page draws the map scaled, so a point of the view is a point of the map divided by the scale
			var scale = LayoutSettingsService.MindMapZoomPercent / 100;
			var position = e.GetPosition(MapView);
			var map = new Point(position.X / scale + viewOffset.X, position.Y / scale + viewOffset.Y);

			foreach (var place in sentLayout.Nodes)
			{
				if (map.X < place.X || map.X > place.X + place.Width || map.Y < place.Y || map.Y > place.Y + place.Height)
					continue;

				if (place.Node.IsMore)
					continue;

				var item = place.Node.Item;

				// Only what a drop can go into takes one: a folder, an executable or a script
				return (item.PrimaryItemAttribute == StorageItemTypes.Folder && !StorageTrashBinService.IsUnderTrashBin(item.ItemPath)) || item.IsExecutable || item.IsScriptFile
					? item
					: null;
			}

			return null;
		}

		protected override void OnViewUnavailable(Exception error)
		{
			// Without a web view the map cannot be drawn: the page says so and leaves the folder in a layout that works
			MissingText.Text = Strings.MindMapWebViewMissing.GetLocalizedResource();
			MissingLink.Content = Strings.MindMapWebViewInstall.GetLocalizedResource();
			MissingPanel.Visibility = Visibility.Visible;

			FolderSettings?.ToggleLayoutModeDetailsView(true);
		}

		private async void MissingLink_Click(object sender, RoutedEventArgs e)
		{
			await Launcher.LaunchUriAsync(new Uri("https://developer.microsoft.com/microsoft-edge/webview2/"));
		}

		// The base class reads the collection view, which this page never fills: its rows come from the tree
		protected override IEnumerable<ListedItem> GetAllItems()
			=> Tree?.Visible.Where(node => !node.IsMore).Select(node => node.Item) ?? [];

		protected override int GetItemId(ListedItem item)
			=> Tree?.Find(item)?.Index ?? -1;

		protected override ListedItem? GetItemById(int id)
			=> id >= 0 && id < sentNodes.Count ? sentNodes[id].Item : null;

		protected override void ScrollItemIntoView(ListedItem item)
		{
			if (Tree?.Find(item) is { } node)
				Send(new ScrollToNodeMessage("scrollToNode", node.Index), WebViewMessageContext.Default.ScrollToNodeMessage);
		}

		protected override void ScrollToTop()
		{
			// A timeline shows its top from the corner time runs from, which is where its root is
			if (IsTimeline && isPageReady)
			{
				var (x, y) = (0d, 0d);

				// Time that runs backwards starts in the corner at the far end of the axis
				if (TimelineFlow == MindMapTimelineFlow.Backward && sentLayout is { } layout)
					(x, y) = TimelineOrientation == MindMapTimelineOrientation.Vertical ? (0d, layout.Height) : (layout.Width, 0d);

				Send(new ScrollToMessage("scrollTo", x, y), WebViewMessageContext.Default.ScrollToMessage);
				return;
			}

			LocateRoot();
		}

		// The way the map grows, which only the mind map has: every other structure grows to the right
		private MindMapGrowthDirection EffectiveGrowth
			=> LayoutSettingsService.MindMapStructure is MindMapStructure.MindMap
				? LayoutSettingsService.MindMapDirection
				: MindMapGrowthDirection.Right;

		// Whether the map is a timeline, and the options a timeline is drawn with
		private bool IsTimeline => LayoutSettingsService.MindMapStructure is MindMapStructure.Timeline;

		private MindMapTimelineOrientation TimelineOrientation => LayoutSettingsService.MindMapTimelineOrientation;

		private MindMapTimelinePlacement TimelinePlacement => LayoutSettingsService.MindMapTimelinePlacement;

		private MindMapTimelineFlow TimelineFlow => LayoutSettingsService.MindMapTimelineFlow;

		// Brings the root of the map that was drawn last into the view, wherever the map grows: to the right
		// the root lies in the top-left corner, to the left in the top-right corner, and both ways in the
		// middle of the view. The page hears nothing before its script says that it is ready, which is
		// when the root is shown.
		private void LocateRoot()
		{
			if (sentLayout is not { } layout || Tree is not { } tree || !isPageReady)
				return;

			// A timeline shows its root wherever time runs from: the view goes as far as it must to show it
			if (IsTimeline)
			{
				Send(new ScrollToNodeMessage("scrollToNode", tree.Root.Index), WebViewMessageContext.Default.ScrollToNodeMessage);
				return;
			}

			switch (EffectiveGrowth)
			{
				case MindMapGrowthDirection.Left:
					// The script keeps the view inside the map, which puts the right edge of the map against that of the view
					Send(new ScrollToMessage("scrollTo", layout.Width, 0), WebViewMessageContext.Default.ScrollToMessage);
					break;

				case MindMapGrowthDirection.Both:
					Send(new ScrollToNodeMessage("scrollToNode", tree.Root.Index, Center: true), WebViewMessageContext.Default.ScrollToNodeMessage);
					break;

				default:
					Send(new ScrollToMessage("scrollTo", 0, 0), WebViewMessageContext.Default.ScrollToMessage);
					break;
			}
		}

		protected override void RefreshItemsOpacity()
			=> RenderMap();

		protected override void RefreshItemThumbnails()
			=> EnqueueIconLoads();

		protected override Task OnItemsDroppedAsync(string destination)
			=> RefreshFoldersAsync([destination]);

		protected override void OnSelectionChanged()
		{
			// The root stands for the folder that is open, so commands must never get hold of it
			if (Tree?.Root.Item is { } root && Selection.Contains(root))
				RemoveFromSelection(root);

			// The keyboard follows the selection: a show-more row it was on loses the focus
			ReleaseMoreFocus();
		}

		// Takes the focus of the keyboard off the show-more row that had it
		private void ReleaseMoreFocus()
		{
			if (focusedMore is null)
				return;

			focusedMore = null;
			Send(new FocusMessage("focus", -1), WebViewMessageContext.Default.FocusMessage);
		}

		// The messages of the page

		protected override void OnWebMessage(JsonElement message)
		{
			try
			{
				OnWebMessageCore(message);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not answer a message of its page.", ex);
			}
		}

		private void OnWebMessageCore(JsonElement message)
		{
			if (message.ValueKind is not JsonValueKind.Object || !message.TryGetProperty("type", out var type))
				return;

			switch (type.GetString())
			{
				case "ready":
					// The page says so again whenever its document was loaded, which put the view back to the corner
					isPageReady = true;
					RenderMap();
					LocateRoot();
					break;

				case "click":
					OnClick(message);
					break;

				case "dblclick":
					OnDoubleClick(message);
					break;

				case "handle":
					if (GetNodeById(message) is { } handleNode)
						_ = LogFailureAsync(ToggleNodeAsync(handleNode));
					break;

				case "more":
					OnMore(message);
					break;

				case "contextmenu":
					if (GetNodeById(message) is { IsMore: true })
						break;

					base.OnWebMessage(message);
					break;

				case "zoom":
					OnZoom(message);
					break;

				case "key":
					OnKey(message);
					break;

				case "scroll":
					viewOffset = new Point(message.GetProperty("x").GetDouble(), message.GetProperty("y").GetDouble());
					break;

				case "size":
					viewSize = new Size(message.GetProperty("w").GetDouble(), message.GetProperty("h").GetDouble());
					break;

				case "rename":
					OnRenameCommitted(message);
					break;

				case "renameCancel":
					EndRename();
					break;

				case "renameInvalid":
					FileNameTeachingTip.IsOpen = true;
					break;

				case "exported":
					OnExported(message);
					break;

				default:
					base.OnWebMessage(message);
					break;
			}
		}

		private MindMapNode? GetNodeById(JsonElement message)
			=> message.TryGetProperty("id", out var id) && GetItemById(id.GetInt32()) is { } item && Tree?.Find(item) is { } node
				? node
				: null;

		private async void OnClick(JsonElement message)
		{
			try
			{
				await OnClickCore(message);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not answer a click.", ex);
			}
		}

		private async Task OnClickCore(JsonElement message)
		{
			var ctrl = message.TryGetProperty("ctrl", out var ctrlElement) && ctrlElement.GetBoolean();
			var shift = message.TryGetProperty("shift", out var shiftElement) && shiftElement.GetBoolean();
			var part = message.TryGetProperty("part", out var partElement) ? partElement.GetString() : "row";
			var node = GetNodeById(message);

			// The empty map: a tap clears the selection and takes the focus of the keyboard off a show-more
			// row, which the selection does not do while nothing is selected
			if (node is null)
			{
				anchorNode = null;
				ClearSelection();
				ReleaseMoreFocus();
				return;
			}

			if (node.IsMore)
			{
				ShowMore(node);
				return;
			}

			if (ctrl)
			{
				if (Selection.Contains(node.Item))
					RemoveFromSelection(node.Item);
				else
					AddToSelection(node.Item);
			}
			else if (shift && anchorNode is { } anchor && Tree is { } tree)
			{
				var first = Math.Min(anchor.Index, node.Index);
				var last = Math.Max(anchor.Index, node.Index);
				SetSelection(tree.Visible.Skip(first).Take(last - first + 1).Where(n => n != tree.Root && !n.IsMore).Select(n => n.Item));
			}
			else
			{
				anchorNode = node;
				SetSelection([node.Item]);
			}

			// Clicking the current folder or its property text only selects the node.
			if (node == Tree?.Root || part == "property")
			{
				if (IsRenamingItem)
					await CommitRenameAsync();

				return;
			}

			// Skip the opening when a modifier is held: those leave the selection to the click
			if (ctrl || shift)
				return;

			var item = node.Item;

			// Check if the setting to open items with a single click is turned on
			if ((item.PrimaryItemAttribute is StorageItemTypes.File && UserSettingsService.FoldersSettingsService.OpenFilesWithSingleClick.ShouldOpenWithSingleClick(Microsoft.UI.Input.PointerDeviceType.Mouse)) ||
				(item.PrimaryItemAttribute is StorageItemTypes.Folder && UserSettingsService.FoldersSettingsService.OpenFoldersWithSingleClick.ShouldOpenWithSingleClick(Microsoft.UI.Input.PointerDeviceType.Mouse)))
			{
				ResetRenameDoubleClick();
				await OpenItemOrMindMapAsync(item);
				return;
			}

			if (IsRenamingItem && item == RenamingItem)
			{
				// A tap this soon after the tap that started renaming is the second click of a double click
				EndRename();
				ResetRenameDoubleClick();
				await OpenItemOrMindMapAsync(item);
				return;
			}

			if (part == "name")
				CheckRenameDoubleClick(item);
			else if (IsRenamingItem)
				await CommitRenameAsync();
		}

		private async void OnDoubleClick(JsonElement message)
		{
			try
			{
				await OnDoubleClickCore(message);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not answer a double click.", ex);
			}
		}

		private async Task OnDoubleClickCore(JsonElement message)
		{
			if (GetNodeById(message) is not { } node || node == Tree?.Root || node.IsMore)
				return;

			if (IsRenamingItem)
				EndRename();

			ResetRenameDoubleClick();
			await OpenItemOrMindMapAsync(node.Item);
		}

		private void OnMore(JsonElement message)
		{
			if (GetNodeById(message) is { IsMore: true } node)
				ShowMore(node);
		}

		private void ShowMore(MindMapNode node)
		{
			if (Tree is not { } tree || node.Parent is not { } folder)
				return;

			if (node.IsMoreFolders)
				tree.ShowAllFolders(folder);
			else
				tree.ShowAllFiles(folder);

			RenderMap();
		}

		// Shows what a show-more row withholds from the keyboard, as a click on it does, and puts the
		// keyboard on the first item the row withheld, which a click does not do
		private void ShowMoreFromKeyboard(MindMapNode node)
		{
			if (Tree is not { } tree || node.Parent is not { } folder)
				return;

			var first = tree.FirstNewlyShownChild(folder, node.IsMoreFolders);

			ShowMore(node);

			// The row is gone with what it withheld: the keyboard goes on from the first item it withheld
			focusedMore = null;

			if (first is not null)
				ItemManipulationModel.SetSelectedItem(first.Item);
		}

		private void OnZoom(JsonElement message)
		{
			var delta = message.TryGetProperty("delta", out var element) ? element.GetInt32() : 0;

			if (delta == 0)
				return;

			LayoutSettingsService.MindMapZoomPercent = MindMapZoomMetrics.Step(LayoutSettingsService.MindMapZoomPercent, delta);
		}

		private async void OnKey(JsonElement message)
		{
			try
			{
				await OnKeyCore(message);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not answer a key.", ex);
			}
		}

		private async Task OnKeyCore(JsonElement message)
		{
			if (ParentShellPageInstance is null || IsRenamingItem)
				return;

			var key = message.TryGetProperty("key", out var keyElement) ? keyElement.GetString() : null;
			var ctrl = message.TryGetProperty("ctrl", out var ctrlElement) && ctrlElement.GetBoolean();
			var shift = message.TryGetProperty("shift", out var shiftElement) && shiftElement.GetBoolean();
			var menu = message.TryGetProperty("menu", out var menuElement) && menuElement.GetBoolean();

			switch (key)
			{
				case "a" when ctrl:
					{
						var commands = Ioc.Default.GetRequiredService<ICommandManager>();
						await commands[new HotKey(Keys.A, KeyModifiers.Ctrl)].ExecuteAsync();
					}
					break;

				case "Enter" when !menu && ctrl && !shift:
					{
						foreach (var folder in Selection.Where(file => file.PrimaryItemAttribute == StorageItemTypes.Folder))
							await NavigationHelpers.OpenPathInNewTab(folder.ItemPath);
					}
					break;

				case "Enter" when !menu && ctrl && shift:
					{
						if (ParentShellPageInstance is { } parentShellPage &&
							Selection.FirstOrDefault(item => item.PrimaryItemAttribute == StorageItemTypes.Folder) is { } folder)
						{
							NavigationHelpers.OpenInSecondaryPane(parentShellPage, folder);
						}
					}
					break;

				case "Enter" when menu:
					FilePropertiesHelpers.OpenPropertiesWindow(ParentShellPageInstance);
					break;

				case " ":
					break;

				default:
					if (!shift && !menu && GetDirection(key) is { } direction && IsMapDirectionKey(direction))
					{
						await NavigateAsync(direction);
						break;
					}

					// Every other key is a shortcut of the shell: the command it is bound to runs on what is selected
					if (GetKeys(message) is { } keys)
					{
						var modifiers = (ctrl ? KeyModifiers.Ctrl : KeyModifiers.None)
							| (menu ? KeyModifiers.Alt : KeyModifiers.None)
							| (shift ? KeyModifiers.Shift : KeyModifiers.None);

						await Ioc.Default.GetRequiredService<ICommandManager>()[new HotKey(keys, modifiers)].ExecuteAsync();
					}
					break;
			}
		}

		// The key of a message, which the page sends as the code of the key it is
		private static Keys? GetKeys(JsonElement message)
		{
			if (!message.TryGetProperty("code", out var element) || element.GetString() is not { } code)
				return null;

			if (code.Length == 4 && code.StartsWith("Key", StringComparison.Ordinal) && Enum.TryParse<Keys>(code[3..], out var letter))
				return letter;

			if (code.Length == 6 && code.StartsWith("Digit", StringComparison.Ordinal) && Enum.TryParse<Keys>("Number" + code[5..], out var digit))
				return digit;

			return code switch
			{
				"Delete" => Keys.Delete,
				"Backspace" => Keys.Back,
				"Enter" or "NumpadEnter" => Keys.Enter,
				"Escape" => Keys.Escape,
				"Tab" => Keys.Tab,
				"Space" => Keys.Space,
				"Insert" => Keys.Insert,
				"Home" => Keys.Home,
				"End" => Keys.End,
				"PageUp" => Keys.PageUp,
				"PageDown" => Keys.PageDown,
				"ArrowLeft" => Keys.Left,
				"ArrowRight" => Keys.Right,
				"ArrowUp" => Keys.Up,
				"ArrowDown" => Keys.Down,
				_ when code.StartsWith("F", StringComparison.Ordinal) && Enum.TryParse<Keys>(code, out var function) => function,
				_ => null,
			};
		}

		private static MindMapDirection? GetDirection(string? key) => key switch
		{
			"ArrowUp" => MindMapDirection.Up,
			"ArrowDown" => MindMapDirection.Down,
			"ArrowLeft" => MindMapDirection.Left,
			"ArrowRight" => MindMapDirection.Right,
			"Home" => MindMapDirection.Home,
			"End" => MindMapDirection.End,
			_ => null,
		};

		// Whether a direction key does something in the map. With the keyboard on a node it always does,
		// if only to keep the selection at the top; without one it needs a node other than the root.
		private bool IsMapDirectionKey(MindMapDirection direction)
			=> Tree is { } tree && (GetKeyboardNode(tree) is not null || GetUnselectedTarget(tree, direction) is not null);

		// The node of the selected item, or null while nothing is selected
		private MindMapNode? GetSelectedNode(MindMapTree tree)
			=> SelectedItem is { } selected ? tree.Find(selected) : null;

		// The node the keyboard is on: the show-more row that took its focus while the map still draws
		// it, or else the node of the selected item
		private MindMapNode? GetKeyboardNode(MindMapTree tree)
			=> focusedMore is { IsVisible: true } ? focusedMore : GetSelectedNode(tree);

		// Where a key lands while the keyboard is on no node: the first or the last node, the root left
		// out. A show-more row is a node the keys can land on.
		private static MindMapNode? GetUnselectedTarget(MindMapTree tree, MindMapDirection direction)
			=> direction switch
			{
				MindMapDirection.End => tree.Visible.LastOrDefault(node => node != tree.Root),
				MindMapDirection.Up or MindMapDirection.Down or MindMapDirection.Home => tree.Visible.FirstOrDefault(node => node != tree.Root),
				_ => null,
			};

		// The way the keys go into a branch and back out of it, with the side of every child the root shows,
		// true for the left: the way the map grows, which is both ways for a timeline, whose items lie on
		// the side of the axis their block stands on
		private (MindMapGrowthDirection Growth, IReadOnlyList<bool>? Sides) GrowthForKeys(MindMapTree tree)
		{
			if (IsTimeline)
			{
				var shown = tree.GetShownChildren(tree.Root);

				// A block grows to the left where the Left key enters it, nowhere else
				var sides = shown
					.Select(node => MindMapLayout.IsLeftBranch(tree, node, TimelineOrientation, TimelinePlacement, TimelineFlow))
					.ToArray();

				// A root that shows nothing is entered from the side its handle is on, which expands it in place
				if (shown.Count == 0)
					return (MindMapLayout.IsLeftBranch(tree, tree.Root, TimelineOrientation, TimelinePlacement, TimelineFlow) ? MindMapGrowthDirection.Left : MindMapGrowthDirection.Right, sides);

				return (MindMapGrowthDirection.Both, sides);
			}

			var growth = EffectiveGrowth;

			// The side of every branch, which the map grows both ways by; a map that grows one way has none
			return (growth, growth is MindMapGrowthDirection.Both ? branchSides.Of(tree) : null);
		}

		// Moves the selection or the focus of the keyboard the way the direction key says, the way the map
		// grows. The root is never selected: the keys that reach it keep what is selected where it is, and
		// Home goes to the first node instead.
		private async Task NavigateAsync(MindMapDirection direction)
		{
			if (Tree is not { } tree)
				return;

			var (growth, sides) = GrowthForKeys(tree);
			var current = GetKeyboardNode(tree);

			// With the keyboard on no node, the key goes to the first or the last node
			if (current is null)
			{
				if (GetUnselectedTarget(tree, direction) is { } target)
					MoveKeyboardTo(target, direction);

				return;
			}

			// A show-more row on the axis of a timeline lies on neither side of it, so either side key points into it
			var onTheAxis = IsTimeline && current == focusedMore && current.Parent == tree.Root
				&& (direction is MindMapDirection.Left or MindMapDirection.Right);

			var next = onTheAxis ? null : MindMapNavigation.Move(tree, current, direction, growth, sides);

			if (next is null)
			{
				// Left and Right lead nowhere when they ask to expand or to collapse the node in place
				var enters = onTheAxis || MindMapNavigation.GoesIntoBranch(tree, current, direction, growth, sides);
				var wayBack = (direction is MindMapDirection.Left or MindMapDirection.Right) && !enters;

				if (enters && current == focusedMore)
				{
					// The key points into the show-more row: it shows what it withheld
					ShowMoreFromKeyboard(current);
				}
				else if (enters && !current.IsExpanded && current.IsFolder)
				{
					// The key points into a folder that is folded: it expands in place
					var session = generation;

					await ToggleNodeAsync(current);

					// The page moved on while the folder loaded
					if (session != generation)
						return;
				}
				else if (wayBack && current.IsExpanded && current.IsFolder)
				{
					// The key is the way back out of a folder that is open: it collapses in place
					tree.Toggle(current);
					RenderMap();
				}

				// A toggled node rebuilt the map: the keyboard goes on from the node that is still selected
				ItemManipulationModel.FocusSelectedItems();
				return;
			}

			MoveKeyboardTo(next, direction);
		}

		// Puts the keyboard on the node a key leads to. Any node but the root is selected; the root is
		// never selected, and a show-more row is no item, so it only takes the focus of the keyboard.
		private void MoveKeyboardTo(MindMapNode node, MindMapDirection direction)
		{
			if (Tree is not { } tree)
				return;

			if (node == tree.Root)
			{
				// Up and the way back have reached the top of the map: what is selected stays so
				if (direction != MindMapDirection.Home)
					return;

				// A map that shows nothing but its root has no first node to go to
				if (tree.Visible.Skip(1).FirstOrDefault() is not { } first)
					return;

				node = first;
			}

			if (node.IsMore)
			{
				// The row is no item: the selection makes way for the focus of the keyboard
				ClearSelection();
				focusedMore = node;
				Send(new FocusMessage("focus", node.Index), WebViewMessageContext.Default.FocusMessage);
				Send(new ScrollToNodeMessage("scrollToNode", node.Index), WebViewMessageContext.Default.ScrollToNodeMessage);
			}
			else
			{
				ItemManipulationModel.SetSelectedItem(node.Item);
			}

			// The view takes the focus of the keyboard, and what is selected is scrolled to
			ItemManipulationModel.FocusSelectedItems();
		}

		private void LayoutSettingsService_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			try
			{
				LayoutSettingsChanged(e.PropertyName);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not follow a change of its settings.", ex);
			}
		}

		private void LayoutSettingsChanged(string? propertyName)
		{
			if (propertyName == nameof(ILayoutSettingsService.MindMapInitialDepth))
			{
				// Collapsing first closes what a smaller depth takes away; expanding from the root then
				// opens again what a smaller depth had closed before. A timeline opens no level by itself:
				// the depth is read when everything is expanded.
				if (Tree is { } tree && !IsTimeline)
				{
					tree.CollapseDeeperThan(LayoutSettingsService.MindMapInitialDepth);
					_ = LogFailureAsync(ExpandAllAsync());
				}
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapMaxFileRows))
			{
				if (Tree is { } tree)
				{
					tree.SetFileCap(LayoutSettingsService.MindMapMaxFileRows);
					RenderMap();
				}
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapMaxFolderRows))
			{
				if (Tree is { } tree)
				{
					tree.SetFolderCap(LayoutSettingsService.MindMapMaxFolderRows);
					RenderMap();
				}
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapZoomPercent))
			{
				// The layout does not change with the zoom: the page scales what it draws
				Send(new ZoomMessage("zoom", LayoutSettingsService.MindMapZoomPercent), WebViewMessageContext.Default.ZoomMessage);

				// Brings the first selected node back into view
				if (Selection.FirstOrDefault() is { } first)
					ScrollItemIntoView(first);
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapDirection))
			{
				RenderMap();

				// Only the mind map takes another direction, which moves its root to another corner of the map
				if (LayoutSettingsService.MindMapStructure is MindMapStructure.MindMap)
					LocateRoot();
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapStructure))
			{
				ReadPropertySettings();
				// The structure the map was drawn in, as the settings hold the new one already
				var wasTimeline = drawnStructure == MindMapStructure.Timeline;

				// The root shows its children in the order of the structure: by their time in a timeline,
				// by the sort settings of the folder otherwise. What the user opened below them stays.
				if (Tree is { } tree && ParentShellPageInstance?.ShellViewModel is { } shellViewModel)
					tree.RefreshChildren(tree.Root, OrderRootChildren(Snapshot(shellViewModel)));

				RenderMap();

				if (IsTimeline)
				{
					// A timeline is shown from its root
					LocateRoot();
				}
				else if (wasTimeline)
				{
					// No level was loaded for the timeline: the other structures get theirs, and a map that grows
					// both ways splits its branches again by the rows they take up once the levels are in
					initialLevelsPending = true;
					_ = LogFailureAsync(ExpandAllAsync());
				}
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapTimeAxis))
			{
				// The items take their places by the other time; what the user opened below them stays
				if (Tree is { } tree && ParentShellPageInstance?.ShellViewModel is { } shellViewModel)
					tree.RefreshChildren(tree.Root, OrderRootChildren(Snapshot(shellViewModel)));

				RenderMap();
			}
			else if (propertyName is nameof(ILayoutSettingsService.MindMapTimelineOrientation) or nameof(ILayoutSettingsService.MindMapTimelineFlow))
			{
				// The axis runs another way, which moves the root to another end of the map
				RenderMap();

				if (IsTimeline)
					LocateRoot();
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapTimelinePlacement))
			{
				RenderMap();
			}
			else if (propertyName == nameof(ILayoutSettingsService.MindMapProperties))
			{
				ReadPropertySettings();
				RenderMap();
			}
			else if (propertyName is nameof(ILayoutSettingsService.MindMapBranchColors)
				or nameof(ILayoutSettingsService.MindMapPropertyPosition)
				or nameof(ILayoutSettingsService.MindMapThemePreset)
				or nameof(ILayoutSettingsService.MindMapMaxNodeWidth)
				or nameof(ILayoutSettingsService.MindMapCornerRadius)
				or nameof(ILayoutSettingsService.MindMapConnectorWidth)
				or nameof(ILayoutSettingsService.MindMapBorderWidth))
			{
				RenderMap();
			}
		}

		private void ShellViewModel_ItemLoadStatusChanged(object? sender, ItemLoadStatusChangedEventArgs e)
		{
			// Loads of other folders report here too while navigation is under way
			if (e.Status == ItemLoadStatusChangedEventArgs.ItemLoadStatus.Complete &&
				e.Path == ParentShellPageInstance?.ShellViewModel?.WorkingDirectory)
			{
				StartSession(showRoot: true);
			}
		}

		private void ShellViewModel_DirectoryInfoUpdated(object? sender, EventArgs e)
		{
			var shellViewModel = ParentShellPageInstance?.ShellViewModel;

			// Every batch of a running enumeration raises this event as well; the Complete event starts the session then
			if (shellViewModel is null || shellViewModel.IsLoadingItems)
				return;

			bool changed;

			try
			{
				// The end of a load and folder size updates raise it without a change. Keeping the tree keeps
				// what the user expanded; the map is reloaded only when the nodes under the root really differ.
				changed = Tree is null || HasRootContentChanged(shellViewModel);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not tell whether the folder changed.", ex);
				changed = true;
			}

			// Every other structure keeps its tree where the listing shows the same items. A timeline goes on
			// all the same: the shell may hold other items of the same paths and times now, which its nodes
			// are to take, and the map is drawn again with the times as they are
			if (!changed && !IsTimeline)
			{
				if (propertyChoices.Count > 0 && Tree is { } currentTree)
				{
					var items = OrderRootChildren(Snapshot(shellViewModel));
					if (RefreshPropertyItems(currentTree, currentTree.Root, items))
						RenderMap();
				}
				return;
			}

			// A timeline only puts the items on its axis in the order of their times again, which keeps
			// what the user opened below them; every other structure loads a session
			if (IsTimeline && Tree is { } tree)
			{
				try
				{
					// The nodes take the items of the listing even where their order stayed, which shows the
					// times as they are now; the map is drawn again whatever the listing changed
					tree.RefreshChildren(tree.Root, OrderRootChildren(Snapshot(shellViewModel)), takeItems: true);
					RenderMap();
				}
				catch (Exception ex)
				{
					LogFailure("The mind map could not put the items of its timeline in order again.", ex);
				}

				return;
			}

			StartSession();
		}

		// The shell asks for the top of the page when a listing completes, before the session of that listing
		// starts: the root is shown again here, once the map is sent. A session that a change of the open
		// folder starts keeps the view where the user left it.
		private void StartSession(bool showRoot = false)
		{
			try
			{
				StartSessionCore();

				if (showRoot)
					LocateRoot();
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not be loaded.", ex);
			}
		}

		private void StartSessionCore()
		{
			var shellViewModel = (ParentShellPageInstance
				?? throw new InvalidOperationException("The mind map layout must be associated with a shell page."))
				.GetRequiredShellViewModel();

			generation++;
			loadCts.Cancel();
			loadCts = new CancellationTokenSource();
			StopPropertyLoads();
			propertyCatalog = null;

			var rootItem = shellViewModel.CurrentFolder ?? CreateRootItem(shellViewModel);

			// Some paths build the current folder without an opacity, and its default of 0 hides the card;
			// it is set here the way ResetItemOpacity sets it for the listed items
			rootItem.Opacity = rootItem.IsHiddenItem ? Constants.UI.DimItemOpacity : 1d;

			var tree = new MindMapTree(rootItem, LayoutSettingsService.MindMapMaxFileRows, LayoutSettingsService.MindMapMaxFolderRows);
			Tree = tree;

			// The show-more row the keyboard was on belongs to the tree that was replaced
			focusedMore = null;

			var items = OrderRootChildren(Snapshot(shellViewModel));
			tree.SetChildren(tree.Root, items);

			// The rows of the map before this one are gone with the tree
			requestedIcons.Clear();
			iconUrls.Clear();

			// The depth setting holds on entering the view
			tree.CollapseDeeperThan(LayoutSettingsService.MindMapInitialDepth);

			RenderMap();

			// A timeline shows nothing below its axis until the user opens a folder. Otherwise a listing that
			// already holds what lies below the folder would be listed again at every level: the levels are
			// loaded by hand then, one folder at a time
			if (!IsTimeline && !ListsItemsBelowTheFolder(shellViewModel, items))
			{
				// Every branch weighs a single row until the levels are in: they split the sides again once, when they are
				initialLevelsPending = true;
				_ = LogFailureAsync(LoadLevelsAsync(LayoutSettingsService.MindMapInitialDepth));
			}
		}

		// Whether the listing holds items that do not lie in the folder itself. A recursive filter lists
		// them all at once, and so does a listing of search results.
		private static bool ListsItemsBelowTheFolder(ShellViewModel shellViewModel, IReadOnlyList<ListedItem> items)
		{
			if (shellViewModel.IsRecursiveFilterActive)
				return true;

			var root = (shellViewModel.WorkingDirectory ?? string.Empty).TrimEnd('\\');

			foreach (var item in items)
			{
				if (string.IsNullOrEmpty(item.ItemPath))
					continue;

				var parent = SystemIO.Path.GetDirectoryName(item.ItemPath)?.TrimEnd('\\') ?? string.Empty;

				if (!string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
					return true;
			}

			return false;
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

		// The children of the root in the order the tree shows them: by their time, the newest first, in a
		// timeline, and in the order of the folder's sort settings in every other structure
		private List<ListedItem> OrderRootChildren(List<ListedItem> items)
			=> IsTimeline
				? MindMapTimelineOrder.Order(OrderChildren(items), LayoutSettingsService.MindMapTimeAxis)
				: OrderChildren(items);

		// Whether the rows under the root would come out other than the ones the tree shows
		private bool HasRootContentChanged(ShellViewModel shellViewModel)
		{
			var shownPaths = Tree?.Root.Children?.Select(node => node.Item.ItemPath);

			if (shownPaths is null)
				return true;

			return !OrderRootChildren(Snapshot(shellViewModel))
				.Select(item => item.ItemPath)
				.SequenceEqual(shownPaths);
		}

		// The items the shell shows, read one by one. Taking them all at once reads how many there are
		// and copies them in two steps, and a listing that grows in between, as a recursive filter makes
		// it, throws.
		private static List<ListedItem> Snapshot(ShellViewModel shellViewModel)
		{
			var items = new List<ListedItem>();

			foreach (var item in shellViewModel.FilesAndFolders)
				items.Add(item);

			return items;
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

			// Only the load a session starts with splits the branches again; a later one in the same session finds nothing to take
			var initial = initialLevelsPending;
			initialLevelsPending = false;

			// A listing that is still in flight when this method returns must still be able to release the gate
			var gate = new SemaphoreSlim(MaxFolderLoadsAtOnce, MaxFolderLoadsAtOnce);
			var startedPerLevel = new Dictionary<int, int>();
			var loads = new List<Task>();
			var stopped = false;

			// The folders that arrived since the last drawing are drawn by this timer, a few times a second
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
						RenderMap();
				};

				void StartLevel(int level)
				{
					// The folders of the last level are boundary nodes: their children are not loaded. A timeline
					// shows no level below its axis until the user opens a folder
					if (stopped || level >= requestedDepth || IsTimeline)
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
							: await shellViewModel.ListFolderItemsWithStorageFallbackAsync(folder.Path, token);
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
						// The depth went down while the folder loaded, or the map became a timeline in the
						// meantime: the folder then stays collapsed
						tree.SetChildren(folder, OrderChildren(items), expand: folder.Level < requestedDepth && !IsTimeline);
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

				RenderMap();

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

				// The levels the session starts with are in, or those a timeline held back while it was shown:
				// the branches are split by the rows they take up, this once
				if (initial || initialLevelsPending)
					branchSides.Rebalance(tree);

				initialLevelsPending = false;

				RenderMap();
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

		internal async Task ExpandAllAsync()
		{
			try
			{
				await ExpandAllCoreAsync();
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not be expanded.", ex);
			}
		}

		private async Task ExpandAllCoreAsync()
		{
			var tree = Tree;

			if (tree is null)
				return;

			var depth = LayoutSettingsService.MindMapInitialDepth;

			// Level by level from the root: a level is visible only once the one above it is expanded.
			// Starting at 1 opens a root that a depth of 1 collapsed.
			for (var level = 1; level < depth; level++)
				tree.ExpandLoadedFolders(level);

			RenderMap();

			// A listing that already holds what lies below the folder would be listed again
			if (ParentShellPageInstance?.ShellViewModel is { } shellViewModel
				&& ListsItemsBelowTheFolder(shellViewModel, tree.Root.Children?.Select(node => node.Item).ToList() ?? []))
				return;

			await LoadLevelsAsync(depth);
		}

		internal void CollapseAll()
		{
			if (Tree is not { } tree)
				return;

			tree.CollapseAll();
			RenderMap();
			ScrollToTop();
		}

		internal void ScrollToRoot()
			=> LocateRoot();

		// Searches the drawn map for the query and draws it again. The nodes whose name or AI lines
		// hold the query stay as they are and the other drawn nodes are dimmed, all of them when
		// nothing matches. A hit below a collapsed folder is revealed for the new query; the folders
		// fold freely afterwards.
		internal void SetSearch(string? query)
		{
			try
			{
				searchQuery = query?.Trim() ?? string.Empty;

				if (Tree is { } tree)
					tree.Reveal(tree.FindAll(searchQuery, ShowsAiLines ? MatchesAiText : null));

				RenderMap();
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not be searched.", ex);
			}
		}

		// Whether one of the AI lines drawn below a node's name holds the query
		private bool MatchesAiText(MindMapNode node)
			=> MindMapAiLines.MatchesQuery(node.Item, node.IsMore, searchQuery);

		// Selects the hit after or before the selected one, going round at the ends, and scrolls it
		// into view. The focus stays where it is, so the search box keeps receiving the keys.
		// A hit below a folder folded since the query came is revealed first.
		internal void NextSearchHit(bool backward)
		{
			try
			{
				NextSearchHitCore(backward);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not go to a hit of its search.", ex);
			}
		}

		private void NextSearchHitCore(bool backward)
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

				if (tree.Reveal([hit]))
					RenderMap();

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
				RenderMap();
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
			RenderMap();

			try
			{
				var items = await shellViewModel.ListFolderItemsWithStorageFallbackAsync(path, token);

				// The session moved on while the folder was read: the result belongs to a map that is gone
				if (token.IsCancellationRequested || session != generation)
					return;

				tree.SetChildren(node, OrderChildren(items), expand: true);
				RenderMap();
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the load
			}
		}

		/// <summary>
		/// Lists the folders at the given paths again and hangs their children back onto the tree. A
		/// child that is still there keeps its node, with what it has loaded and whether it is
		/// expanded, and takes the item of the listing. A child that is new gets a node and one that
		/// is gone is dropped. The map is drawn once at the end, when a folder changed.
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

					var items = await shellViewModel.ListFolderItemsWithStorageFallbackAsync(path, token);

					// The map was loaded again or left while the folder was listed: the listing belongs to a map that is gone
					if (token.IsCancellationRequested || session != generation)
						return;

					// Looked up again: the tree is touched with a folder it holds right now and nothing else
					if (tree.FindFolder(path) is not { IsLoading: false } current || current == tree.Root)
						continue;

					if (RefreshPropertyItems(tree, current, OrderChildren(items)))
						changed = true;
				}
			}
			catch (OperationCanceledException)
			{
				// A newer session or leaving the page cancelled the listing
				return;
			}
			catch (Exception ex)
			{
				// A folder that cannot be listed again keeps what it shows
				LogFailure("The mind map could not list a folder again.", ex);
				return;
			}

			if (changed)
				RenderMap();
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

			var selectedItems = Selection;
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
				App.Logger.LogWarning(ex, "A load of the mind map failed.");
			}
		}

		// Whether the item is the folder that is open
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

		// The rename

		public override void StartRenameItem()
			=> StartRename();

		protected override void StartRename()
		{
			if (SelectedItem is not { } item || Tree?.Find(item) is not { } node || node == Tree?.Root || IsRenamingItem)
				return;

			var showExtension = ShouldShowExtensionInRename(item);
			var text = (showExtension ? item.ItemNameRaw ?? item.Name : item.Name) ?? string.Empty;
			var selectedLength = text.Length;

			if (!item.IsShortcut && (showExtension || UserSettingsService.FoldersSettingsService.ShowFileExtensions))
				selectedLength -= item.FileExtension?.Length ?? 0;

			RenamingItem = item;
			OldItemName = text;
			IsRenamingItem = true;

			Send(new RenameMessage("rename", node.Index, text, Math.Max(0, selectedLength)), WebViewMessageContext.Default.RenameMessage);
			RenderMap();
		}

		private async void OnRenameCommitted(JsonElement message)
		{
			try
			{
				await OnRenameCommittedCore(message);
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not finish a rename.", ex);
			}
		}

		private async Task OnRenameCommittedCore(JsonElement message)
		{
			if (RenamingItem is not { } item || !message.TryGetProperty("text", out var text))
				return;

			var newName = text.GetString() ?? string.Empty;

			EndRename();
			await CommitRenameCoreAsync(item, newName);
		}

		private async Task CommitRenameAsync()
		{
			if (RenamingItem is not { } item)
				return;

			// The page commits the text it holds; a rename that was never opened has nothing to commit
			EndRename();
			await Task.CompletedTask;
		}

		private void EndRename()
		{
			if (!IsRenamingItem)
				return;

			IsRenamingItem = false;
			RenamingItem = null;

			Send(new RenameMessage("rename", -1, null, 0), WebViewMessageContext.Default.RenameMessage);

			if (redrawPending)
			{
				redrawPending = false;
				RenderMap();
			}
		}

		// The drawing

		public IReadOnlyList<ListedItem> GetItems() => drawnItems;

		// What a failure of the page is written to. The file logger writes an exception in place of the
		// message, so the exception is put into the message here to keep both.
		private static void LogFailure(string what, Exception error)
			=> App.Logger.LogError("{What}{NewLine}{Error}", what, Environment.NewLine, error);

		/// <summary>
		/// Lays the tree out and sends it to the page. A drawing waits until a rename has ended, which
		/// the page holds its box in. A drawing that fails is written to the log: it must not take the
		/// window down with it.
		/// </summary>
		internal void RenderMap()
		{
			try
			{
				RenderMapCore();
			}
			catch (Exception ex)
			{
				LogFailure("The mind map could not be drawn.", ex);
			}
		}

		private void RenderMapCore()
		{
			if (Tree is not { } tree)
				return;

			// The show-more row the keyboard was on is not drawn any more: the focus went with it
			if (focusedMore is { IsVisible: false })
				focusedMore = null;

			CrashBreadcrumbs.Mark($"render the map: {tree.Visible.Count} nodes");

			if (IsRenamingItem)
			{
				redrawPending = true;
				return;
			}

			// The hits only say which drawn nodes a query dims: the map stays folded as the user left it
			searchHits = tree.FindAll(searchQuery, ShowsAiLines ? MatchesAiText : null);

			// Nothing is dimmed without a query; a query without a single hit dims everything that is drawn
			dimmed = [];

			if (searchQuery.Length > 0)
			{
				var hits = searchHits.ToHashSet();
				dimmed = tree.Visible.Where(node => !hits.Contains(node)).ToHashSet();
			}

			var metrics = zoomMetrics with { MaxColumnWidth = LayoutSettingsService.MindMapMaxNodeWidth };
			var structure = LayoutSettingsService.MindMapStructure;
			var growth = EffectiveGrowth;

			// The organization chart writes its names upright, which gives its cards a size of their own
			var upright = structure is MindMapStructure.OrgChart;

			// A map that grows both ways splits the branches of the root between its two sides, which the layout and the handles go by
			leftBranches = growth is MindMapGrowthDirection.Both ? branchSides.Of(tree) : null;
			var properties = MeasureProperties(tree, growth, metrics);

			// A timeline runs along an axis by the options of its own, and shows no lines below the names
			var layout = structure is MindMapStructure.Timeline
				? MindMapLayout.Arrange(tree, node => NaturalWidth(node, growth), metrics, TimelineOrientation, TimelinePlacement, TimelineFlow, LabelWidth)
				: MindMapLayout.Arrange(
					tree, WidthOf, metrics, structure, rootAtTop: true, upright ? UprightCardSize : null,
					nodeHeight: ShowsAiLines ? NodeHeightOf : null,
					growth: growth, leftBranches: leftBranches);

			double WidthOf(MindMapNode node)
				=> properties?[node.Index] is { } card ? card.Width + HorizontalPadding(node, growth) : NaturalWidth(node, growth);

			double NodeHeightOf(MindMapNode node)
				=> properties?[node.Index]?.Height ?? MindMapAiLines.NodeHeight(metrics, MindMapAiLines.LineCount(node.Item, node.IsMore));

			sentNodes = tree.Visible;
			sentLayout = layout;
			drawnStructure = structure;

			// The root and every drawn node, each once, for a structure that draws AI lines, and for a
			// timeline, which writes the time of its items on its axis
			ListedItem[] watched = ShowsAiLines || structure is MindMapStructure.Timeline
				? tree.Visible.Where(node => !node.IsMore).Select(node => node.Item).Distinct<ListedItem>(ReferenceEqualityComparer.Instance).ToArray()
				: [];

			// A structure that draws no AI lines offers the session nothing
			ListedItem[] items = ShowsAiLines ? watched : [];

			// The watches follow the drawn items on every drawing, so that a page shown again watches its items
			// although they did not change. They are lined up before the session hears of a new list, because
			// the session fills what the cache holds as soon as it does. A timeline is watched for the time of
			// its items too, which the shell changes in place without telling the page
			if (isNavigatedTo)
				WatchAiLines(watched);

			// A session reads the list on its own thread, so it is told only after the list was replaced.
			if (!drawnItems.SequenceEqual<ListedItem>(items, ReferenceEqualityComparer.Instance))
			{
				drawnItems = items;

				ItemsChanged?.Invoke(this, EventArgs.Empty);
			}

			var palette = ResolvePalette();
			var selected = Selection.ToHashSet();
			var nodes = new MapNode[layout.Nodes.Count];

			for (var i = 0; i < layout.Nodes.Count; i++)
				nodes[i] = BuildNode(layout.Nodes[i], selected, palette, upright, growth, properties?[i]);

			var edges = new MapEdge[layout.Edges.Count];

			for (var i = 0; i < edges.Length; i++)
			{
				var edge = layout.Edges[i];
				edges[i] = new MapEdge(
					edge.Kind switch
					{
						MindMapEdgeKind.Polyline => "polyline",
						MindMapEdgeKind.Brace => "brace",
						MindMapEdgeKind.Axis => "axis",
						_ => "curve",
					},
					// The axis of a timeline belongs to no branch: it takes the color of the connectors
					edge.Kind == MindMapEdgeKind.Axis ? palette.Connector : ConnectorColor(tree, edge.Child, palette),
					edge.Points ?? [edge.X1, edge.Y1, edge.X2, edge.Y2]);
			}

			// The times of a timeline, each where the layout put it; one without a text is left out
			MapLabel[]? labels = null;

			if (layout.Labels is { } times)
			{
				var withText = new List<MapLabel>(times.Count);

				foreach (var time in times)
				{
					if (LabelText(time.Node) is { Length: > 0 } text)
						withText.Add(new MapLabel(time.X, time.Y, time.Width, time.Height, text, time.AlignEnd));
				}

				if (withText.Count > 0)
					labels = withText.ToArray();
			}

			// The view follows the root wherever the map moves it: in a mind map that grows to the left or
			// both ways, and in a timeline that stands upright, where a block on the left pushes the axis
			// aside, or that runs backwards, where the root lies at the far end of a map that gets wider
			var message = new MapMessage(
				"map",
				layout.Width,
				layout.Height,
				LayoutSettingsService.MindMapZoomPercent,
				new MapMetrics(zoomMetrics.FontSize, zoomMetrics.IconSize, zoomMetrics.NodeHeight, zoomMetrics.RowHeight),
				new MapStyle(
					LayoutSettingsService.MindMapCornerRadius,
					LayoutSettingsService.MindMapConnectorWidth,
					LayoutSettingsService.MindMapBorderWidth),
				FontFamily,
				palette,
				nodes,
				edges,
				TranslationFont: $"{MindMapStyle.TranslationFontFamily}, {FontFamily}",
				AnchorRoot: growth is MindMapGrowthDirection.Left or MindMapGrowthDirection.Both
					|| (structure is MindMapStructure.Timeline && (TimelineOrientation == MindMapTimelineOrientation.Vertical || TimelineFlow == MindMapTimelineFlow.Backward)),
				Labels: labels);

			sentMessage = message;
			Send(message, WebViewMessageContext.Default.MapMessage);

			// What the page was told to draw, for a session that cannot be watched
			App.Logger.LogInformation("The mind map drew {Nodes} nodes and {Edges} lines in the structure {Structure}.", nodes.Length, edges.Length, structure);

			UpdateItemCount();
			EnqueueIconLoads();
			QueuePropertyLoads(watched, layout);
		}

		// Watches the items the map draws for the lines a session writes and, in a timeline, for the time
		// of an item, and lets go of the ones it stopped drawing
		private void WatchAiLines(ListedItem[] items)
		{
			if (aiWatched.Count > 0)
			{
				var drawn = new HashSet<ListedItem>(items, ReferenceEqualityComparer.Instance);

				foreach (var watched in aiWatched.Keys.Where(watched => !drawn.Contains(watched)).ToArray())
				{
					watched.PropertyChanged -= aiWatched[watched];
					aiWatched.Remove(watched);
				}
			}

			foreach (var item in items)
			{
				if (aiWatched.ContainsKey(item))
					continue;

				PropertyChangedEventHandler handler = WatchedItem_PropertyChanged;

				item.PropertyChanged += handler;
				aiWatched.Add(item, handler);
			}
		}

		// A translation or a summary of a drawn item arrived, or failed to, or the time of an item changed,
		// which the shell does in place without a word to the page. A session writes on its own thread, so
		// the change is handed to the thread of the page, which draws it together with the ones that arrive
		// until the timer ticks.
		private void WatchedItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			var aiLine = e.PropertyName is nameof(ListedItem.TranslatedName) or nameof(ListedItem.AiSummary)
				or nameof(ListedItem.TranslatedNameError) or nameof(ListedItem.AiSummaryError);
			var time = e.PropertyName is nameof(ListedItem.ItemDateModified) or nameof(ListedItem.ItemDateCreated);
			if (!aiLine && !time && e.PropertyName is not (nameof(ListedItem.ShellPropertyValues)
				or nameof(ListedItem.FileSize) or nameof(ListedItem.IsCalculatingSize) or nameof(ListedItem.ItemType)
				or nameof(ListedItem.ItemNameRaw) or nameof(ListedItem.Name) or nameof(ListedItem.ItemPath)
				or nameof(ListedItem.SyncStatusString) or nameof(RecycleBinItem.ItemDateDeleted) or nameof(RecycleBinItem.ItemOriginalPath)))
			{
				return;
			}

			DispatcherQueue.TryEnqueue(() =>
			{
				// A change that was on its way while the page was left has nothing left to draw
				if (!isNavigatedTo)
					return;

				if (!aiLine && !(time && IsTimeline) && propertyChoices.Count == 0)
					return;

				if (e.PropertyName == nameof(ListedItem.ItemPath))
					StopPropertyLoads();

				aiDirty = true;
				StartAiRedrawTimer();
			});
		}

		// The timer is made when a line changes for the first time. One that counts already goes on
		// counting, so that a session which writes without a pause is still drawn from time to time.
		private void StartAiRedrawTimer()
		{
			if (aiRedrawTimer is null)
			{
				aiRedrawTimer = DispatcherQueue.CreateTimer();
				aiRedrawTimer.Interval = TimeSpan.FromMilliseconds(FillInRedrawIntervalMilliseconds);
				aiRedrawTimer.IsRepeating = true;
				aiRedrawTimer.Tick += AiRedrawTimer_Tick;
			}

			if (!aiRedrawTimer.IsRunning)
				aiRedrawTimer.Start();
		}

		// The timer runs while lines keep changing and stops at a tick that finds none. A rename that is
		// under way holds the drawing back until it ends.
		private void AiRedrawTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
		{
			if (!aiDirty)
			{
				sender.Stop();
				return;
			}

			aiDirty = false;
			RenderMap();
		}

		// The width of a row: the card padding, three column gaps, the icon, the name and the handle,
		// and two pixels so that a name that just fits is not trimmed by rounding. A handle at the left
		// edge of the card takes the room of a handle and a gap more, and a card without one at the
		// right edge does without its room.
		private double NaturalWidth(MindMapNode node, MindMapGrowthDirection growth)
		{
			var name = NameWidth(node);

			if (ShowsAiLines)
			{
				var item = node.Item;

				if (MindMapAiLines.ShowsTranslation(item, node.IsMore))
					name = Math.Max(name, MeasureName(item.TranslatedName!, FontWeights.Normal, zoomMetrics.FontSize, MindMapStyle.TranslationFontFamily));

				if (MindMapAiLines.ShowsSummary(item, node.IsMore))
					name = Math.Max(name, MeasureName(item.AiSummary!, FontWeights.Normal, zoomMetrics.FontSize - 2));
			}

			return HorizontalPadding(node, growth) + 7 + zoomMetrics.IconSize + name + 2;
		}

		// Whether the node has a handle at the left edge of its card: where the children of a mind map
		// that grows to the left lie, those of a branch on the left of one that grows both ways, and
		// those of a node of a timeline whose block is the mirror of one on the right. The root of a map
		// that grows both ways has a handle on each edge, but only while a branch of it is on the left.
		private bool HasLeftHandle(MindMapNode node, MindMapGrowthDirection growth)
		{
			if (LayoutSettingsService.MindMapStructure is MindMapStructure.Timeline)
				return node.IsExpandable && Tree is { } tree && MindMapLayout.IsLeftBranch(tree, node, TimelineOrientation, TimelinePlacement, TimelineFlow);

			if (LayoutSettingsService.MindMapStructure is not MindMapStructure.MindMap || !node.IsExpandable)
				return false;

			if (growth is MindMapGrowthDirection.Left)
				return true;

			// The left handle is there only while a branch of the root is drawn on the left
			return growth is MindMapGrowthDirection.Both
				&& leftBranches is { } sides && sides.Any(left => left)
				&& (node == Tree?.Root || branchSides.IsLeft(node));
		}

		// Whether the node has a handle at the right edge of its card, on the side of its children unless
		// they are on the left; the root of a map that grows both ways has a handle on each edge
		private bool HasRightHandle(MindMapNode node, MindMapGrowthDirection growth)
			=> node.IsExpandable && (!HasLeftHandle(node, growth) || (node == Tree?.Root && growth is MindMapGrowthDirection.Both));

		private double NameWidth(MindMapNode node)
			=> MeasureName(DisplayName(node), FontWeightOf(node.Level, node.IsFolder), zoomMetrics.FontSize + (node.Level == 1 ? 1 : 0));

		// The time of an item on the axis of a timeline as its label writes it: the time the way the list
		// shows it, the way it is where the list shows nothing of it, or a dash where it is unknown. Only
		// a real item on the axis has one.
		private string LabelText(MindMapNode node)
		{
			if (Tree is not { } tree || node.IsMore || node.Parent != tree.Root)
				return string.Empty;

			var axis = LayoutSettingsService.MindMapTimeAxis;
			var item = node.Item;

			// The list writes a blank for a time it has none to show, so the time is asked first
			var time = MindMapTimelineOrder.TimeOf(item, axis);

			if (time == DateTimeOffset.MinValue)
				return "—";

			var text = axis is MindMapTimeAxis.Created ? item.ItemDateCreated : item.ItemDateModified;

			return string.IsNullOrWhiteSpace(text)
				? time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
				: text;
		}

		// The width of the time of a node, which only an item on the axis of a timeline takes, with two
		// pixels more than the text measures: the page cuts the text to the box it lies in
		private double LabelWidth(MindMapNode node)
		{
			var text = LabelText(node);

			return text.Length == 0 ? 0 : MeasureName(text, FontWeights.Normal, zoomMetrics.FontSize - 2) + 2;
		}

		private static string DisplayName(MindMapNode node)
			=> node.IsMoreFolders
				? Strings.MindMapMoreFolders.GetLocalizedFormatResource(node.Parent?.HiddenFolderCount ?? 0)
				: node.IsMoreFiles
					? Strings.MindMapMoreFiles.GetLocalizedFormatResource(node.Parent?.HiddenFileCount ?? 0)
					: node.Name;

		private static Windows.UI.Text.FontWeight FontWeightOf(int level, bool isFolder)
			=> level == 1 ? FontWeights.Bold : isFolder ? FontWeights.SemiBold : FontWeights.Normal;

		private double MeasureName(string text, Windows.UI.Text.FontWeight weight, double size, string? family = null)
		{
			var key = (text, weight.Weight, size, family ?? string.Empty);

			if (!nameWidths.TryGetValue(key, out var width))
			{
				width = family is null
					? UIHelpers.MeasureTextWidth(text, weight, size)
					: UIHelpers.MeasureTextWidth(text, weight, size, new FontFamily($"{family}, {FontFamily}"));
				nameWidths[key] = width;
			}

			return width;
		}

		// The card of a node that writes its name upright, as the organization chart does: the icon on
		// top, the name in a column of its characters below it, and the handle at the bottom
		private const double UprightPadding = 8;
		private const double UprightGap = 6;
		private const double UprightWidth = 52;
		private const double UprightHandleSize = 22;
		private const int UprightMaxCharacters = 12;

		private static double UprightLineHeight => zoomMetrics.FontSize + 4;

		private static int UprightCharacters(MindMapNode node)
			=> Math.Min(DisplayName(node).Length, UprightMaxCharacters);

		private (double Width, double Height) UprightCardSize(MindMapNode node)
		{
			var hasHandle = node.IsExpandable;

			var height = UprightPadding + zoomMetrics.IconSize + UprightGap
				+ UprightCharacters(node) * UprightLineHeight + UprightGap
				+ (hasHandle ? UprightHandleSize : 0)
				+ UprightPadding;

			return (UprightWidth, height);
		}

		private MapNode BuildNode(MindMapNodeLayout place, HashSet<ListedItem> selected, MindMapPalette palette, bool upright, MindMapGrowthDirection growth, MindMapPropertyLayout? properties)
		{
			var node = place.Node;
			var tree = Tree!;
			var isRoot = node == tree.Root;
			var hasLeftHandle = HasLeftHandle(node, growth);
			var hasHandle = HasRightHandle(node, growth);
			var handleWidth = hasHandle ? 22 : 0;
			var leftHandleWidth = hasLeftHandle ? 22 + 14 : 0;
			var branchColors = LayoutSettingsService.MindMapBranchColors;

			// Where the parts of the card lie: beside each other, or one below the other for a name
			// that is written upright
			double iconX, iconY, nameX, nameY, nameW, nameH, handleX, handleY, handleLeftX;

			if (upright)
			{
				iconX = place.X + (place.Width - zoomMetrics.IconSize) / 2;
				iconY = place.Y + UprightPadding;
				nameX = place.X + 4;
				nameW = Math.Max(0, place.Width - 8);
				nameY = iconY + zoomMetrics.IconSize + UprightGap;
				nameH = UprightCharacters(node) * UprightLineHeight;
				handleY = hasHandle ? place.Y + place.Height - UprightPadding - UprightHandleSize : 0;
				handleX = place.X + (place.Width - UprightHandleSize) / 2;
				handleLeftX = 0;
			}
			else
			{
				nameY = place.Y + (properties?.NameY ?? 0);
				iconX = place.X + 10 + leftHandleWidth + (properties?.NameX ?? 0);
				iconY = nameY + zoomMetrics.NodeHeight / 2 - zoomMetrics.IconSize / 2;
				nameX = iconX + zoomMetrics.IconSize + 7;
				var contentWidth = properties?.NameWidth ?? place.Width - 20 - 14 - handleWidth - leftHandleWidth;
				nameW = Math.Max(0, contentWidth - zoomMetrics.IconSize - 7);
				nameH = place.Height;
				handleX = place.X + place.Width - 10 - handleWidth;
				handleY = place.Y + place.Height / 2 - 11;
				handleLeftX = hasLeftHandle ? place.X + 10 : 0;
			}

			var mapNode = new MapNode(
				node.Index,
				node.Parent is { Index: >= 0 } parent ? parent.Index : -1,
				place.X,
				place.Y,
				place.Width,
				place.Height,
				place.CenterY,
				node.Level,
				DisplayName(node),
				node.IsFolder,
				node.IsExpanded,
				node.IsLoading,
				hasHandle,
				node.IsMore,
				dimmed.Contains(node),
				selected.Contains(node.Item),
				RenamingItem == node.Item,
				isRoot ? palette.Root : node.IsFolder ? palette.Card : null,
				node.IsFolder
					? branchColors && !isRoot
						? palette.Branches[tree.GetBranchIndex(node) % palette.Branches.Length]
						: palette.CardStroke
					: null,
				isRoot ? palette.RootText : node.IsMore ? palette.Root : palette.Text,
				IconKeyOf(node),
				upright,
				iconX,
				iconY,
				nameX,
				nameY,
				nameW,
				nameH,
				handleX,
				handleY,
				HandleLeft: hasLeftHandle,
				HandleLeftX: handleLeftX,
				Focused: node == focusedMore,
				Properties: properties?.Lines.Select(line => line with
				{
					X = place.X + 10 + leftHandleWidth + line.X,
					Y = place.Y + line.Y,
				}).ToArray());

			if (!ShowsAiLines || node.IsMore)
				return mapNode;

			var item = node.Item;
			var firstLineCenter = nameY + zoomMetrics.NodeHeight / 2;
			var (translationOffset, summaryOffset) = MindMapAiLines.LineOffsets(zoomMetrics, item, node.IsMore);

			return mapNode with
			{
				Translation = MindMapAiLines.ShowsTranslation(item, node.IsMore) ? item.TranslatedName : null,
				Summary = MindMapAiLines.ShowsSummary(item, node.IsMore) ? item.AiSummary : null,
				TranslationError = string.IsNullOrEmpty(item.TranslatedNameError) ? null : item.TranslatedNameError,
				SummaryError = string.IsNullOrEmpty(item.AiSummaryError) ? null : item.AiSummaryError,
				TranslationY = firstLineCenter + translationOffset,
				SummaryY = firstLineCenter + summaryOffset,
			};
		}

		// The color of the lines that belong to a node
		private string ConnectorColor(MindMapTree tree, MindMapNode node, MindMapPalette palette)
		{
			// The line from the root down to the selected node takes the root's color, with or
			// without the colors of the branches
			if (IsOnPathToSelected(tree, node))
				return palette.Root;

			if (!LayoutSettingsService.MindMapBranchColors)
				return palette.Connector;

			// The edge from the root keeps the root's color as well
			return node.Parent == tree.Root
				? palette.Root
				: palette.Branches[tree.GetBranchIndex(node) % palette.Branches.Length];
		}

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

		// The colors the map is drawn in: those of the preset, or the ones of the app
		private MindMapPalette ResolvePalette()
			=> MindMapThemes.Resolve(LayoutSettingsService.MindMapThemePreset, IsDarkTheme()) ?? AppPalette();

		private MindMapPalette AppPalette() => new(
			ToCss(backgroundBrush),
			ToCss(folderBackgroundBrush),
			ToCss(folderBorderBrush),
			ToCss(textBrush),
			ToCss(rootBackgroundBrush),
			ToCss(rootForegroundBrush),
			ToCss(connectorBrush),
			ToCss(chipBackgroundBrush),
			ToCss(chipBorderBrush),
			ToCss(chipTextBrush),
			ToCss(handleBackgroundBrush),
			ToCss(handleBorderBrush),
			ToCss(rootBackgroundBrush),
			BranchBrushes.Select(brush => ToCss(brush)).ToArray());

		// Whether the app is dark right now, the way the actions that switch the theme decide it
		private static bool IsDarkTheme()
		{
			var mode = Ioc.Default.GetRequiredService<IAppThemeModeService>().AppThemeMode;

			if (mode is ElementTheme.Light or ElementTheme.Dark)
				return mode is ElementTheme.Dark;

			if (MainWindow.Instance?.Content is FrameworkElement root && root.ActualTheme is ElementTheme.Light or ElementTheme.Dark)
				return root.ActualTheme is ElementTheme.Dark;

			return Application.Current.RequestedTheme is ApplicationTheme.Dark;
		}

		private string FontFamily
			=> (Application.Current.Resources["ContentControlThemeFontFamily"] as FontFamily)?.Source ?? "Segoe UI";

		[DynamicWindowsRuntimeCast(typeof(SolidColorBrush))]
		private static string ToCss(Brush brush)
		{
			if (brush is not SolidColorBrush { Color: { } color })
				return "transparent";

			return color.A == 255
				? $"#{color.R:x2}{color.G:x2}{color.B:x2}"
				: string.Create(CultureInfo.InvariantCulture, $"rgba({color.R},{color.G},{color.B},{(color.A / 255d):0.###})");
		}

		// The exports

		/// <summary>
		/// The SVG of the map that was drawn last, or null before the first drawing.
		/// </summary>
		internal string? ExportSvg()
			=> sentMessage is { } message ? MindMapSvgExporter.Export(message, iconUrls, FitName, FitTranslation, FitSummary, FitProperty) : null;

		/// <summary>
		/// Asks the page for a picture of the whole map and returns its bytes, or null when the page
		/// does not answer.
		/// </summary>
		internal async Task<byte[]?> ExportPngAsync()
		{
			if (sentMessage is null || !IsViewReady)
				return null;

			var id = ++exportId;
			var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
			pendingExports[id] = completion;

			try
			{
				Send(new ExportImageMessage("exportImage", id), WebViewMessageContext.Default.ExportImageMessage);

				// A page that is busy or gone must not hold the command up for ever
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
				var data = await completion.Task.WaitAsync(timeout.Token);

				return data is null ? null : Convert.FromBase64String(data);
			}
			catch (Exception ex) when (ex is OperationCanceledException or FormatException)
			{
				return null;
			}
			finally
			{
				pendingExports.Remove(id);
			}
		}

		private void OnExported(JsonElement message)
		{
			if (!message.TryGetProperty("id", out var id) || !pendingExports.TryGetValue(id.GetInt32(), out var completion))
				return;

			completion.TrySetResult(message.TryGetProperty("data", out var data) ? data.GetString() : null);
		}

		// The page is going away: nothing waits for a picture any more
		private void CancelExports()
		{
			foreach (var completion in pendingExports.Values)
				completion.TrySetResult(null);

			pendingExports.Clear();
		}

		// A line of text as it is drawn: the whole text when it fits the room it has, cut off otherwise
		private string FitName(MapNode node)
		{
			var weight = FontWeightOf(node.Level, node.Folder);
			var size = zoomMetrics.FontSize + (node.Level == 1 ? 1 : 0);

			return FitText(node.Name, weight, size, null, node.NameW);
		}

		private string FitTranslation(MapNode node)
			=> FitText(node.Translation ?? string.Empty, FontWeights.Normal, zoomMetrics.FontSize, MindMapStyle.TranslationFontFamily, node.NameW);

		private string FitSummary(MapNode node)
			=> FitText(node.Summary ?? string.Empty, FontWeights.Normal, zoomMetrics.FontSize - 2, null, node.NameW);

		private string FitProperty(MapPropertyLine line)
			=> FitText(line.Text, FontWeights.Normal, zoomMetrics.FontSize - 2, null, line.Width);

		private string FitText(string text, Windows.UI.Text.FontWeight weight, double size, string? family, double room)
		{
			if (MeasureName(text, weight, size, family) <= room)
				return text;

			var start = 0;
			var end = text.Length;
			while (start < end)
			{
				var middle = (start + end + 1) / 2;
				var length = char.IsHighSurrogate(text[middle - 1]) ? middle - 1 : middle;
				if (MeasureName(text[..length] + "…", weight, size, family) <= room)
					start = middle;
				else
					end = middle - 1;
			}

			if (start > 0 && char.IsHighSurrogate(text[start - 1]))
				start--;

			return text[..start] + "…";
		}

		// The icons

		// The key the page draws an icon by: one for folders and one per extension
		private static string IconKeyOf(MindMapNode node)
			=> node.IsMore ? string.Empty : node.IsFolder ? "folder" : "file:" + (node.Item.FileExtension ?? string.Empty).ToLowerInvariant();

		// Asks for the icons the drawn nodes need and sends the ones that arrived
		private void EnqueueIconLoads()
		{
			if (Tree is not { } tree || ParentShellPageInstance?.ShellViewModel is not { } shellViewModel)
				return;

			var wanted = new Dictionary<string, MindMapNode>();

			foreach (var node in tree.Visible)
			{
				if (node.IsMore)
					continue;

				var key = IconKeyOf(node);

				if (!requestedIcons.Add(key))
					continue;

				wanted[key] = node;
			}

			if (wanted.Count == 0)
				return;

			var size = (uint)Math.Max(16, zoomMetrics.IconSize * 2);

			_ = SafetyExtensions.IgnoreExceptions(async () =>
			{
				var icons = Ioc.Default.GetRequiredService<IIconCacheService>();
				var loaded = new Dictionary<string, string>();

				foreach (var (key, node) in wanted)
				{
					var bytes = await icons.GetIconAsync(node.Path, node.Item.FileExtension, node.IsFolder, size);

					if (bytes is null || bytes.Length == 0)
						continue;

					var url = ToDataUrl(bytes);

					if (url is null)
						continue;

					iconUrls[key] = url;
					loaded[key] = url;
				}

				if (loaded.Count > 0)
					Send(new IconsMessage("icons", loaded), WebViewMessageContext.Default.IconsMessage);
			}, App.Logger);
		}

		// The address of an icon the page can draw, or null when the bytes are of a kind a canvas cannot show
		private static string? ToDataUrl(byte[] bytes)
		{
			var mime = bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 ? "image/png"
				: bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D ? "image/bmp"
				: bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? "image/jpeg"
				: null;

			return mime is null ? null : $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
		}

		// The status bar counts the nodes that are drawn, the root not included
		private void UpdateItemCount()
		{
			var visibleNodeCount = VisibleNodeCount;
			StatusBarViewModel.DirectoryItemCount = $"{visibleNodeCount} {Strings.Items.GetLocalizedFormatResource(visibleNodeCount)}";

			// The base class reads the collection view for this, which the rows of the map do not come from
			ParentShellPageInstance?.ToolbarViewModel.HasItem = Tree?.Root.Children is { Count: > 0 };
		}
	}
}
