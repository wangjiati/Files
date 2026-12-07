// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using Files.App.ViewModels.Layouts;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Windows.Foundation;
using WinRT;

namespace Files.App.Views.Layouts
{
	/// <summary>
	/// A layout page that draws its items in a web view instead of in a list. The page owns the model
	/// and the layout and sends what is drawn; the web view draws it, finds what is under the pointer
	/// and reports what the user did. Every page of this kind needs a web view in its XAML, a folder
	/// of scripts to serve it, and a handler for the messages the scripts send.
	/// </summary>
	public abstract class WebViewLayoutPage : BaseLayoutPage
	{
		// The items the page has selected, in the order they were selected
		private readonly List<ListedItem> selection = [];

		// The items a drag that is being started carries
		private IList<ListedItem>? pendingDragItems;

		private bool isViewReady;

		/// <summary>
		/// The web view of the page, which its XAML names.
		/// </summary>
		protected abstract WebView2 View { get; }

		/// <summary>
		/// The folder the scripts of the page are served from.
		/// </summary>
		protected abstract string AssetFolder { get; }

		/// <summary>
		/// The host name the scripts are served under.
		/// </summary>
		protected abstract string AssetHostName { get; }

		/// <summary>
		/// The page of that host to open.
		/// </summary>
		protected abstract string AssetPage { get; }

		/// <summary>
		/// Whether the web view is ready to draw.
		/// </summary>
		protected bool IsViewReady => isViewReady;

		/// <summary>
		/// The items the page has selected.
		/// </summary>
		protected IReadOnlyList<ListedItem> Selection => selection;

		/// <summary>
		/// The items a select-all or an invert-selection works on.
		/// </summary>
		protected virtual IEnumerable<ListedItem> SelectableItems => GetAllItems();

		private FrameworkElement RootAppElement
		{
			[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
			get => (FrameworkElement)MainWindow.Instance.Content;
		}

		// Overridden methods

		protected override void InitializeCommandsViewModel()
		{
			var parentShellPage = ParentShellPageInstance
				?? throw new InvalidOperationException("The layout page must be associated with a shell page before its commands are initialized.");

			CommandsViewModel = new BaseLayoutViewModel(parentShellPage, ItemManipulationModel);
		}

		protected override void HookEvents()
		{
			UnhookEvents();

			ItemManipulationModel.FocusFileListInvoked += ItemManipulationModel_FocusFileListInvoked;
			ItemManipulationModel.SelectAllItemsInvoked += ItemManipulationModel_SelectAllItemsInvoked;
			ItemManipulationModel.ClearSelectionInvoked += ItemManipulationModel_ClearSelectionInvoked;
			ItemManipulationModel.InvertSelectionInvoked += ItemManipulationModel_InvertSelectionInvoked;
			ItemManipulationModel.AddSelectedItemInvoked += ItemManipulationModel_AddSelectedItemInvoked;
			ItemManipulationModel.RemoveSelectedItemInvoked += ItemManipulationModel_RemoveSelectedItemInvoked;
			ItemManipulationModel.SetSelectedItemsInvoked += ItemManipulationModel_SetSelectedItemsInvoked;
			ItemManipulationModel.FocusSelectedItemsInvoked += ItemManipulationModel_FocusSelectedItemsInvoked;
			ItemManipulationModel.StartRenameItemInvoked += ItemManipulationModel_StartRenameItemInvoked;
			ItemManipulationModel.ScrollIntoViewInvoked += ItemManipulationModel_ScrollIntoViewInvoked;
			ItemManipulationModel.ScrollToTopInvoked += ItemManipulationModel_ScrollToTopInvoked;
			ItemManipulationModel.SetDragModeForItemsInvoked += ItemManipulationModel_SetDragModeForItemsInvoked;
			ItemManipulationModel.RefreshItemThumbnailInvoked += ItemManipulationModel_RefreshItemThumbnail;
			ItemManipulationModel.RefreshItemsThumbnailInvoked += ItemManipulationModel_RefreshItemsThumbnail;
		}

		protected override void UnhookEvents()
		{
			if (ItemManipulationModel is null)
				return;

			ItemManipulationModel.FocusFileListInvoked -= ItemManipulationModel_FocusFileListInvoked;
			ItemManipulationModel.SelectAllItemsInvoked -= ItemManipulationModel_SelectAllItemsInvoked;
			ItemManipulationModel.ClearSelectionInvoked -= ItemManipulationModel_ClearSelectionInvoked;
			ItemManipulationModel.InvertSelectionInvoked -= ItemManipulationModel_InvertSelectionInvoked;
			ItemManipulationModel.AddSelectedItemInvoked -= ItemManipulationModel_AddSelectedItemInvoked;
			ItemManipulationModel.RemoveSelectedItemInvoked -= ItemManipulationModel_RemoveSelectedItemInvoked;
			ItemManipulationModel.SetSelectedItemsInvoked -= ItemManipulationModel_SetSelectedItemsInvoked;
			ItemManipulationModel.FocusSelectedItemsInvoked -= ItemManipulationModel_FocusSelectedItemsInvoked;
			ItemManipulationModel.StartRenameItemInvoked -= ItemManipulationModel_StartRenameItemInvoked;
			ItemManipulationModel.ScrollIntoViewInvoked -= ItemManipulationModel_ScrollIntoViewInvoked;
			ItemManipulationModel.ScrollToTopInvoked -= ItemManipulationModel_ScrollToTopInvoked;
			ItemManipulationModel.SetDragModeForItemsInvoked -= ItemManipulationModel_SetDragModeForItemsInvoked;
			ItemManipulationModel.RefreshItemThumbnailInvoked -= ItemManipulationModel_RefreshItemThumbnail;
			ItemManipulationModel.RefreshItemsThumbnailInvoked -= ItemManipulationModel_RefreshItemsThumbnail;
		}

		protected override void OnNavigatedTo(NavigationEventArgs e)
		{
			base.OnNavigatedTo(e);

			_ = EnsureViewAsync();
		}

		public override void Dispose()
		{
			UnhookEvents();

			try
			{
				if (View?.CoreWebView2 is { } core)
				{
					core.WebMessageReceived -= OnWebMessageReceived;
					core.Stop();
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "The web view of the layout page could not be stopped.");
			}

			base.Dispose();
		}

		// The web view

		/// <summary>
		/// Creates the web view of the page and opens its scripts. A web view that cannot be created
		/// leaves the page without one, which the page reports.
		/// </summary>
		private async Task EnsureViewAsync()
		{
			try
			{
				await WebViewEnvironment.EnsureAsync(View);

				if (View.CoreWebView2 is not { } core)
					throw new InvalidOperationException("The web view has no core.");

				core.Settings.AreDefaultContextMenusEnabled = false;
				core.Settings.AreDevToolsEnabled = false;
				core.Settings.AreBrowserAcceleratorKeysEnabled = false;
				core.Settings.IsSwipeNavigationEnabled = false;
				core.Profile.PreferredColorScheme = (CoreWebView2PreferredColorScheme)RootAppElement.RequestedTheme;
				core.SetVirtualHostNameToFolderMapping(AssetHostName, AssetFolder, CoreWebView2HostResourceAccessKind.Allow);
				core.WebMessageReceived += OnWebMessageReceived;
				core.Navigate(AssetPage);

				View.DragStarting += OnViewDragStarting;
				View.AllowDrop = true;

				isViewReady = true;
				OnViewReady();
			}
			catch (Exception ex)
			{
				// A page that cannot draw says so: nothing here may take the window down
				App.Logger.LogWarning(ex, "The web view of the layout page could not be created.");
				Trace("the web view could not be created", ex);
				OnViewUnavailable(ex);
			}
		}

		// What the page and its scripts did, for a session that cannot be watched
		private static void Trace(string message, Exception? error = null)
		{
			try
			{
				SystemIO.File.AppendAllText(
					SystemIO.Path.Combine(AppContext.BaseDirectory, "mindmap-webview.log"),
					$"{DateTime.Now:HH:mm:ss} {message} {error}{Environment.NewLine}");
			}
			catch (Exception)
			{
				// A trace that cannot be written is not worth a failure of its own
			}
		}

		/// <summary>
		/// Called once the web view can draw.
		/// </summary>
		protected virtual void OnViewReady()
		{
		}

		/// <summary>
		/// Called when the web view cannot be created, which leaves the page without a way to draw.
		/// </summary>
		protected virtual void OnViewUnavailable(Exception error)
		{
		}

		/// <summary>
		/// Sends a message to the scripts of the page. A web view that is going away, or one whose
		/// process is gone, fails the call: that is written to the log instead of taking the window down.
		/// </summary>
		protected void Send<T>(T message, JsonTypeInfo<T> typeInfo)
		{
			if (!isViewReady || View.CoreWebView2 is not { } core)
				return;

			CrashBreadcrumbs.Mark($"web view message: {typeof(T).Name}");

			try
			{
				core.PostWebMessageAsJson(JsonSerializer.Serialize(message, typeInfo));
			}
			catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
			{
				// The file logger writes an exception in place of the message, so the exception is part of it here
				App.Logger.LogWarning("The web view of the layout page could not be told something.{NewLine}{Error}", Environment.NewLine, ex);
			}
		}

		private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
		{
			JsonElement message;

			try
			{
				message = JsonDocument.Parse(e.WebMessageAsJson).RootElement.Clone();
			}
			catch (JsonException)
			{
				return;
			}

			OnWebMessage(message);
		}

		/// <summary>
		/// Handles a message of the scripts. The messages every page of this kind sends are handled
		/// here when they need nothing of the page: a context menu and a drag of the selection.
		/// </summary>
		protected virtual void OnWebMessage(JsonElement message)
		{
			if (message.ValueKind is not JsonValueKind.Object || !message.TryGetProperty("type", out var type))
				return;

			switch (type.GetString())
			{
				case "log":
					Trace("the page says: " + (message.TryGetProperty("text", out var text) ? text.GetString() : string.Empty));
					break;

				case "contextmenu":
					{
						var point = ReadPoint(message);
						var id = message.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : -1;

						if (id >= 0 && GetItemById(id) is { } item)
							ShowItemContextFlyout(item, point);
						else
							ShowBaseContextFlyout(point);
					}
					break;

				case "drag":
					{
						var ids = message.TryGetProperty("ids", out var idsElement)
							? idsElement.EnumerateArray().Select(x => x.GetInt32()).ToArray()
							: [];
						var items = ids.Select(GetItemById).OfType<ListedItem>().ToList();

						if (items.Count > 0)
							_ = StartDragFromPointAsync(items, ReadPoint(message));
					}
					break;
			}
		}

		private static Point ReadPoint(JsonElement message)
			=> new(
				message.TryGetProperty("x", out var x) ? x.GetDouble() : 0,
				message.TryGetProperty("y", out var y) ? y.GetDouble() : 0);

		/// <summary>
		/// The item of a message, which the page identifies by the number it sent with it.
		/// </summary>
		protected abstract ListedItem? GetItemById(int id);

		// The selection

		/// <summary>
		/// Replaces the selection and tells the page and the shell about it.
		/// </summary>
		protected void SetSelection(IEnumerable<ListedItem> items)
		{
			selection.Clear();
			selection.AddRange(items.Where(item => item is not null).Distinct());

			SelectedItems = selection.ToList();
			SendSelection();
			OnSelectionChanged();
		}

		protected void AddToSelection(ListedItem item)
		{
			if (selection.Contains(item))
				return;

			selection.Add(item);
			SelectedItems = selection.ToList();
			SendSelection();
			OnSelectionChanged();
		}

		protected void RemoveFromSelection(ListedItem item)
		{
			if (!selection.Remove(item))
				return;

			SelectedItems = selection.ToList();
			SendSelection();
			OnSelectionChanged();
		}

		protected void ClearSelection()
		{
			if (selection.Count == 0)
				return;

			selection.Clear();
			SelectedItems = selection.ToList();
			SendSelection();
			OnSelectionChanged();
		}

		protected void SelectAll()
			=> SetSelection(SelectableItems);

		protected void InvertSelection()
			=> SetSelection(SelectableItems.Where(item => !selection.Contains(item)));

		private void SendSelection()
			=> Send(new SelectMessage("select", selection.Select(GetItemId).ToArray()), WebViewMessageContext.Default.SelectMessage);

		/// <summary>
		/// The number the page knows an item by.
		/// </summary>
		protected abstract int GetItemId(ListedItem item);

		/// <summary>
		/// Called after the selection changed, which the page may draw differently.
		/// </summary>
		protected virtual void OnSelectionChanged()
		{
		}

		// The menus and the drag

		/// <summary>
		/// Opens the item menu of the given item at a point of the web view.
		/// </summary>
		protected void ShowItemContextFlyout(ListedItem item, Point position)
			=> RequestItemContextFlyout(View, position, item);

		/// <summary>
		/// Opens the menu of the folder itself at a point of the web view.
		/// </summary>
		protected void ShowBaseContextFlyout(Point position)
			=> RequestBaseContextFlyout(View, position);

		/// <summary>
		/// Starts a drag of the given items from a point of the web view. A web view raises no pointer
		/// events of its own, so a page that can start one says how.
		/// </summary>
		protected virtual Task StartDragFromPointAsync(IList<ListedItem> items, Point position)
		{
			App.Logger.LogWarning("The page cannot start a drag from its web view.");
			return Task.CompletedTask;
		}

		private void OnViewDragStarting(UIElement sender, DragStartingEventArgs e)
		{
			if (pendingDragItems is null)
				return;

			var deferral = e.GetDeferral();

			try
			{
				FillDragData(e.Data, pendingDragItems);
			}
			finally
			{
				deferral.Complete();
			}
		}

		/// <summary>
		/// Marks the items a drag that is about to start carries, which the drag fills its package from.
		/// </summary>
		protected void SetPendingDragItems(IList<ListedItem>? items)
			=> pendingDragItems = items;

		// What the page does for the commands of the shell

		/// <summary>
		/// Brings the item into the view of the page.
		/// </summary>
		protected abstract void ScrollItemIntoView(ListedItem item);

		/// <summary>
		/// Scrolls the page back to its top-left corner.
		/// </summary>
		protected abstract void ScrollToTop();

		/// <summary>
		/// Starts renaming the selected item.
		/// </summary>
		protected virtual void StartRename()
		{
		}

		/// <summary>
		/// Brings the selected item into the view and gives the page the focus.
		/// </summary>
		protected virtual void FocusSelectedItems()
		{
			if (selection.Count > 0)
				ScrollItemIntoView(selection[^1]);

			View.Focus(FocusState.Programmatic);
		}

		/// <summary>
		/// Shows the items the page draws with their opacity again.
		/// </summary>
		protected virtual void RefreshItemsOpacity()
		{
		}

		/// <summary>
		/// Asks for the icons of the selected items again.
		/// </summary>
		protected virtual void RefreshItemThumbnails()
		{
		}

		// The commands of the shell

		private void ItemManipulationModel_FocusFileListInvoked(object? sender, EventArgs e)
			=> View.Focus(FocusState.Programmatic);

		private void ItemManipulationModel_SelectAllItemsInvoked(object? sender, EventArgs e)
			=> SelectAll();

		private void ItemManipulationModel_ClearSelectionInvoked(object? sender, EventArgs e)
			=> ClearSelection();

		private void ItemManipulationModel_InvertSelectionInvoked(object? sender, EventArgs e)
			=> InvertSelection();

		private void ItemManipulationModel_AddSelectedItemInvoked(object? sender, ListedItem e)
			=> AddToSelection(e);

		private void ItemManipulationModel_RemoveSelectedItemInvoked(object? sender, ListedItem e)
			=> RemoveFromSelection(e);

		private void ItemManipulationModel_SetSelectedItemsInvoked(object? sender, IList<ListedItem> e)
			=> SetSelection(e);

		private void ItemManipulationModel_FocusSelectedItemsInvoked(object? sender, EventArgs e)
			=> FocusSelectedItems();

		private void ItemManipulationModel_StartRenameItemInvoked(object? sender, EventArgs e)
			=> StartRename();

		private void ItemManipulationModel_ScrollIntoViewInvoked(object? sender, ListedItem e)
			=> ScrollItemIntoView(e);

		private void ItemManipulationModel_ScrollToTopInvoked(object? sender, EventArgs e)
			=> ScrollToTop();

		private void ItemManipulationModel_SetDragModeForItemsInvoked(object? sender, EventArgs e)
		{
			// The rows of a list switch to a mode in which a drag selects them; the page has no such mode
		}

		private void ItemManipulationModel_RefreshItemThumbnail(object? sender, EventArgs e)
			=> RefreshItemThumbnails();

		private void ItemManipulationModel_RefreshItemsThumbnail(object? sender, EventArgs e)
			=> RefreshItemThumbnails();
	}
}
