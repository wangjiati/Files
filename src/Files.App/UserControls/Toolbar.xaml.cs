// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using Files.App.Helpers.ContextFlyouts;
using Files.App.ViewModels.Settings;
using Files.App.Views.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.IO;
using Windows.System;
using Windows.UI.Core;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using FlyoutPlacementMode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode;

namespace Files.App.UserControls
{
	public sealed partial class Toolbar : UserControl
	{
		private readonly IUserSettingsService UserSettingsService = Ioc.Default.GetRequiredService<IUserSettingsService>();
		private readonly ICommandManager Commands = Ioc.Default.GetRequiredService<ICommandManager>();
		private readonly IModifiableCommandManager ModifiableCommands = Ioc.Default.GetRequiredService<IModifiableCommandManager>();
		private readonly IAddItemService addItemService = Ioc.Default.GetRequiredService<IAddItemService>();
		private readonly DispatcherQueueTimer toolbarRefreshTimer;
		private readonly IContentPageContext PageContext = Ioc.Default.GetRequiredService<IContentPageContext>();
		private UserControls.Menus.FileTagsContextMenu? editTagsMenu;
		private OpenWithMenu? openWithMenu;
		private CurrentInstanceViewModel? subscribedInstanceViewModel;
		private int openWithFlyoutRequestId;
		private readonly List<Action> toggleButtonDetachActions = new();
		private SqlQueryWorkbenchWindow? sqlQueryWorkbenchWindow;

		// The shell page whose content page changes reach the search box: always the active one
		private IShellPage? watchedShellPage;

		[GeneratedDependencyProperty]
		public partial NavigationToolbarViewModel? ViewModel { get; set; }

		[GeneratedDependencyProperty]
		public partial bool ShowPreviewPaneButton { get; set; }

		public Toolbar()
		{
			toolbarRefreshTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
			InitializeComponent();
			Loaded += Toolbar_Loaded;
			Unloaded += Toolbar_Unloaded;
		}

		private void SqlQueryButton_Click(object sender, RoutedEventArgs e)
		{
			try
			{
				if (PageContext.ShellPage?.ShellViewModel is not { } shellViewModel)
				{
					App.Logger.LogWarning("SQL workbench could not resolve the shell view model.");
					return;
				}

				if (sqlQueryWorkbenchWindow is not null)
				{
					sqlQueryWorkbenchWindow.Activate();
					return;
				}

				sqlQueryWorkbenchWindow = new SqlQueryWorkbenchWindow(shellViewModel);
				sqlQueryWorkbenchWindow.Closed += SqlQueryWorkbenchWindow_Closed;
				sqlQueryWorkbenchWindow.Activate();
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Failed to open the SQL workbench.");
			}
		}

		private void SqlQueryWorkbenchWindow_Closed(object sender, WindowEventArgs args)
		{
			if (sqlQueryWorkbenchWindow is { } window)
			{
				window.Closed -= SqlQueryWorkbenchWindow_Closed;
				sqlQueryWorkbenchWindow = null;
			}
		}

		private void Toolbar_Loaded(object sender, RoutedEventArgs e)
		{
			App.AppModel.PropertyChanged += AppModel_PropertyChanged;
			foreach (var cmd in Commands) cmd.PropertyChanged += Command_PropertyChanged;
			RequestToolbarRefresh(true);
			UserSettingsService.AppearanceSettingsService.PropertyChanged += AppearanceSettings_PropertyChanged;
			PageContext.PropertyChanged += PageContext_PropertyChanged;
			WatchShellPage(PageContext.ShellPage);
		}

		private void Toolbar_Unloaded(object sender, RoutedEventArgs e)
		{
			toolbarRefreshTimer.Stop();
			App.AppModel.PropertyChanged -= AppModel_PropertyChanged;
			foreach (var cmd in Commands) cmd.PropertyChanged -= Command_PropertyChanged;
			DetachToggleButtons();
			UserSettingsService.AppearanceSettingsService.PropertyChanged -= AppearanceSettings_PropertyChanged;
			if (editTagsMenu is not null)
				editTagsMenu.TagsChanged -= EditTagsMenu_TagsChanged;
			openWithMenu?.Dispose();
			PageContext.PropertyChanged -= PageContext_PropertyChanged;
			WatchShellPage(null);
		}

		private void AppModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(AppModel.IsMainWindowClosed))
				return;

			if (App.AppModel.IsMainWindowClosed)
				toolbarRefreshTimer.Stop();
			else
				RequestToolbarRefresh(true);
		}

		partial void OnViewModelChanged(NavigationToolbarViewModel? newValue)
		{
			// This also runs when MainPage sets the same view model again, which it does on every navigation.
			// The toolbar is then still refreshed, but once the navigation is done instead of in the middle of it.
			if (newValue?.InstanceViewModel is { } instanceViewModel && instanceViewModel == subscribedInstanceViewModel)
			{
				RequestToolbarRefresh(false);
				return;
			}

			if (subscribedInstanceViewModel is not null)
				subscribedInstanceViewModel.PropertyChanged -= InstanceViewModel_PropertyChanged;

			subscribedInstanceViewModel = newValue?.InstanceViewModel;

			if (subscribedInstanceViewModel is not null)
			{
				subscribedInstanceViewModel.PropertyChanged += InstanceViewModel_PropertyChanged;
				RequestToolbarRefresh(true);
			}
		}

		private void Command_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is not nameof(IRichCommand.IsExecutable) || sender is not IRichCommand cmd
				|| cmd.Code is CommandCodes.None || !cmd.IsAccessibleGlobally)
				return;

			var contextId = ToolbarItemDescriptor.ResolveToolbarSectionId(cmd.Code.ToString(), Commands);
			if (contextId is ToolbarDefaultsTemplate.AlwaysVisibleContextId or ToolbarDefaultsTemplate.OtherContextsContextId)
				return;

			// Debouncing in RequestToolbarRefresh() coalesces rapid IsExecutable changes,
			// so we don't need to check if the context visibility actually changed here.
			// Checking IsContextActive() loops through all commands and is expensive during
			// file selection when many commands' executability changes rapidly.
			RequestToolbarRefresh(false);
		}

		private void InstanceViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(CurrentInstanceViewModel.IsPageTypeNotHome)
				or nameof(CurrentInstanceViewModel.IsPageTypeRecycleBin))
				RequestToolbarRefresh(false);
		}

		private void AppearanceSettings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IAppearanceSettingsService.CustomToolbarItems))
				RequestToolbarRefresh(true);
		}

		private async void EditTagsMenu_TagsChanged(object? sender, EventArgs e)
		{
			if (PageContext.ShellPage is { } shellPage)
			{
				var shellViewModel = shellPage.GetRequiredShellViewModel();
				await shellViewModel.RefreshTagGroups();
			}
		}

		private void RequestToolbarRefresh(bool ignoreDebounce)
		{
			if (App.AppModel.IsMainWindowClosed || !IsLoaded)
				return;

			toolbarRefreshTimer.Debounce(PopulateToolbarItems, TimeSpan.FromMilliseconds(100), ignoreDebounce);
		}

		private void ContextCommandBar_Loaded(object sender, RoutedEventArgs e)
			=> RequestToolbarRefresh(true);

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(AppBarSeparator))]
		private void PopulateToolbarItems()
		{
			if (App.AppModel.IsMainWindowClosed || !IsLoaded || ContextCommandBar is null)
				return;

			DetachToggleButtons();
			ContextCommandBar.PrimaryCommands.Clear();

			var active = GetActiveToolbarContexts();
			var itemsByContext = ToolbarDefaultsTemplate.ResolveToolbarItemsByContext(UserSettingsService.AppearanceSettingsService);

			foreach (var contextId in ToolbarDefaultsTemplate.ContextOrder)
			{
				if (!itemsByContext.TryGetValue(contextId, out var entries) || entries.Count == 0
					|| !ShouldShowContext(contextId, active))
					continue;

				if (contextId != ToolbarDefaultsTemplate.AlwaysVisibleContextId)
					ContextCommandBar.PrimaryCommands.Add(new AppBarSeparator());

				for (int i = 0; i < entries.Count; i++)
				{
					if (CreateToolbarElement(entries[i]) is { } el)
					{
						if (el is FrameworkElement btn and not AppBarSeparator && !ToolbarItemDescriptor.IsSeparatorCode(entries[i].CommandCode ?? ""))
							AttachContextFlyout(btn, contextId, entries[i], i);

						ContextCommandBar.PrimaryCommands.Add(el);
					}
				}
			}

			UpdateCommandBarSeparatorVisibility(ContextCommandBar.PrimaryCommands);
		}

		private HashSet<string> GetActiveToolbarContexts()
		{
			var active = new HashSet<string>(StringComparer.Ordinal) { ToolbarDefaultsTemplate.AlwaysVisibleContextId };
			foreach (var cmd in Commands)
			{
				if (cmd.Code is CommandCodes.None || !cmd.IsAccessibleGlobally || !cmd.IsExecutable) continue;
				var ctxId = ToolbarItemDescriptor.ResolveToolbarSectionId(cmd.Code.ToString(), Commands);
				if (ctxId == ToolbarDefaultsTemplate.RecycleBinContextId && ViewModel?.InstanceViewModel?.IsPageTypeRecycleBin != true)
					continue;
				active.Add(ctxId);
			}
			return active;
		}

		private static bool ShouldShowContext(string contextId, ISet<string> active)
			=> contextId == ToolbarDefaultsTemplate.OtherContextsContextId
				? !active.Any(c => c is not ToolbarDefaultsTemplate.AlwaysVisibleContextId and not ToolbarDefaultsTemplate.OtherContextsContextId)
				: active.Contains(contextId);

		[DynamicWindowsRuntimeCast(typeof(Style))]
		private ICommandBarElement? CreateToolbarElement(ToolbarItemSettingsEntry entry)
		{
			if (!string.IsNullOrEmpty(entry.CommandCode) && ToolbarItemDescriptor.IsSeparatorCode(entry.CommandCode))
				return new AppBarSeparator();

			var (showIcon, showLabel) = (entry.ShowIcon, entry.ShowLabel);

			if (!string.IsNullOrEmpty(entry.CommandGroup)
				&& Commands.Groups.All.FirstOrDefault(g => g.Name == entry.CommandGroup) is { } group)
			{
				showIcon &= !group.Glyph.IsNone;

				if (!showIcon && !showLabel)
					return null;

				var btn = CreateButton(showIcon, showLabel, group.DisplayName, group.DisplayName,
					group.AccessKey, group.AutomationId, group.Glyph);

				if (group is EditTagsCommandGroup)
				{
					if (editTagsMenu is null)
					{
						editTagsMenu = new UserControls.Menus.FileTagsContextMenu(() => PageContext.SelectedItems)
						{
							Placement = FlyoutPlacementMode.Bottom
						};
						editTagsMenu.TagsChanged += EditTagsMenu_TagsChanged;
					}
					btn.Flyout = editTagsMenu;
					btn.IsEnabled = PageContext.SelectedItems.Count > 0
						&& PageContext.PageType is not ContentPageTypes.Home
							and not ContentPageTypes.RecycleBin
							and not ContentPageTypes.None;
				}
				else
				{
					var menuFlyout = new MenuFlyout
					{
						Placement = group is NewItemCommandGroup or OpenWithCommandGroup
						? FlyoutPlacementMode.BottomEdgeAlignedLeft
						: FlyoutPlacementMode.Bottom
					};
					btn.Flyout = menuFlyout;

					menuFlyout.Opening += async (s, _) =>
					{
						try
						{
							await PopulateGroupFlyoutAsync(menuFlyout, group);
						}
						catch (Exception ex)
						{
							Debug.WriteLine(ex);
						}
					};

					btn.IsEnabled = group.Commands.Any(c => c is not CommandCodes.None && Commands[c].IsExecutable);
				}

				btn.Style = (Style)Resources["ToolBarAppBarButtonFlyoutStyle"];

				if (showIcon)
					ApplyIcon(btn, group.Glyph, setContent: true);

				return btn;
			}

			if (!string.IsNullOrEmpty(entry.CommandCode) && Enum.TryParse<CommandCodes>(entry.CommandCode, out var code) && Enum.IsDefined(code) && code != CommandCodes.None)
			{
				var mod = ModifiableCommands[code];
				var cmd = mod.Code != CommandCodes.None ? mod : Commands[code];
				showIcon &= !cmd.Glyph.IsNone;

				if (!showIcon && !showLabel)
					return null;

				if (cmd.IsToggle)
					return CreateToggleButton(cmd, showIcon, showLabel);

				var tooltip = cmd.HotKeyText is null ? cmd.ExtendedLabel : $"{cmd.ExtendedLabel} ({cmd.HotKeyText})";
				var btn = CreateButton(showIcon, showLabel, cmd.ExtendedLabel, tooltip,
					cmd.AccessKey, cmd.AutomationId, cmd.Glyph, cmd.HotKeyText);
				var useStyled = showIcon && !string.IsNullOrEmpty(cmd.Glyph.ThemedIconStyle);

				if (useStyled)
					btn.Style = (Style)Resources["ToolBarAppBarButtonFlyoutStyle"];

				if (showIcon)
					ApplyIcon(btn, cmd.Glyph, setContent: useStyled);

				btn.Command = cmd;

				return btn;
			}

			return null;
		}

		internal static ICommandBarElement? CreatePreviewElement(ToolbarItemDescriptor item, Style flyoutStyle)
		{
			if (item.IsSeparator)
				return new AppBarSeparator();

			var showIcon = item.ShowIcon && item.HasIcon;

			if (!showIcon && !item.ShowLabel)
				return null;

			var useStyled = item.IsGroup || (showIcon && !string.IsNullOrEmpty(item.Glyph.ThemedIconStyle));
			var button = new AppBarButton
			{
				Width = double.NaN,
				MinWidth = showIcon ? 40 : 0,
				Label = item.IsGroup ? item.DisplayName : item.ExtendedDisplayName,
				LabelPosition = item.ShowLabel ? CommandBarLabelPosition.Default : CommandBarLabelPosition.Collapsed,
				IsHitTestVisible = false,
				Style = useStyled ? flyoutStyle : null,
				Flyout = item.IsGroup ? new MenuFlyout() : null,
			};

			if (showIcon)
				ApplyIcon(button, item.Glyph, setContent: useStyled);
			else
				button.Loaded += CollapseIconViewbox;

			return button;
		}

		private AppBarButton CreateButton(bool showIcon, bool showLabel, string label, string tooltip,
			string? accessKey, string? automationId, RichGlyph glyph, string? hotKeyText = null)
		{
			var button = new AppBarButton
			{
				Width = double.NaN,
				MinWidth = showIcon ? 40 : 0,
				Label = label,
				LabelPosition = showLabel ? CommandBarLabelPosition.Default : CommandBarLabelPosition.Collapsed,
			};

			if (!showIcon)
				button.Loaded += CollapseIconViewbox;

			ToolTipService.SetToolTip(button, tooltip);

			if (!string.IsNullOrEmpty(accessKey))
			{
				button.AccessKey = accessKey;
				button.AccessKeyInvoked += AppBarButton_AccessKeyInvoked;
			}

			if (!string.IsNullOrEmpty(automationId))
				AutomationProperties.SetAutomationId(button, automationId);

			if (hotKeyText is not null)
				button.KeyboardAcceleratorTextOverride = hotKeyText;

			return button;
		}

		[DynamicWindowsRuntimeCast(typeof(AppBarToggleButton))]
		private AppBarToggleButton CreateToggleButton(IRichCommand cmd, bool showIcon, bool showLabel)
		{
			var button = new AppBarToggleButton
			{
				Width = double.NaN,
				MinWidth = showIcon ? 40 : 0,
				Label = cmd.ExtendedLabel,
				LabelPosition = showLabel ? CommandBarLabelPosition.Default : CommandBarLabelPosition.Collapsed,
				IsChecked = cmd.IsOn,
				IsEnabled = cmd.IsExecutable,
			};

			if (showIcon)
			{
				if (!string.IsNullOrEmpty(cmd.Glyph.ThemedIconStyle))
					button.Content = cmd.Glyph.ToIcon();

				// The default AppBarToggleButton template presents Icon rather than Content,
				// so themed icons need the PathIcon fallback to be visible
				button.Icon = cmd.Glyph.ToOverflowIcon() ?? cmd.Glyph.ToFontIcon();
			}
			else
			{
				button.Loaded += CollapseIconViewbox;
			}

			ToolTipService.SetToolTip(button, cmd.HotKeyText is null ? cmd.ExtendedLabel : $"{cmd.ExtendedLabel} ({cmd.HotKeyText})");

			if (!string.IsNullOrEmpty(cmd.AccessKey))
			{
				button.AccessKey = cmd.AccessKey;
				button.AccessKeyInvoked += AppBarButton_AccessKeyInvoked;
			}

			if (!string.IsNullOrEmpty(cmd.AutomationId))
				AutomationProperties.SetAutomationId(button, cmd.AutomationId);

			if (cmd.HotKeyText is { } hotKeyText)
				button.KeyboardAcceleratorTextOverride = hotKeyText;

			button.Click += async (sender, _) =>
			{
				await cmd.ExecuteAsync();

				// Executing may leave the state unchanged (e.g. re-invoking the active sort option),
				// in which case no IsOn notification arrives to undo the control's automatic toggle
				((AppBarToggleButton)sender).IsChecked = cmd.IsOn;
			};

			PropertyChangedEventHandler commandPropertyChanged = (_, e) =>
			{
				if (e.PropertyName is nameof(IRichCommand.IsOn))
					button.IsChecked = cmd.IsOn;
				else if (e.PropertyName is nameof(IRichCommand.IsExecutable))
					button.IsEnabled = cmd.IsExecutable;
				else if (e.PropertyName is nameof(IRichCommand.ExtendedLabel))
				{
					button.Label = cmd.ExtendedLabel;
					ToolTipService.SetToolTip(button, cmd.HotKeyText is null ? cmd.ExtendedLabel : $"{cmd.ExtendedLabel} ({cmd.HotKeyText})");
				}
			};
			cmd.PropertyChanged += commandPropertyChanged;
			toggleButtonDetachActions.Add(() => cmd.PropertyChanged -= commandPropertyChanged);

			return button;
		}

		private void DetachToggleButtons()
		{
			foreach (var detach in toggleButtonDetachActions)
				detach();

			toggleButtonDetachActions.Clear();
		}

		internal static void ApplyIcon(AppBarButton button, RichGlyph glyph, bool setContent)
		{
			if (setContent)
				button.Content = glyph.ToIcon();

			button.Icon = glyph.ToFontIcon() ?? glyph.ToOverflowIcon();
		}

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(Viewbox))]
		internal static void CollapseIconViewbox(object sender, RoutedEventArgs e)
		{
			var button = (FrameworkElement)sender;
			button.Loaded -= CollapseIconViewbox;

			if (button.FindDescendant("ContentViewbox") is Viewbox vb)
				vb.Visibility = Visibility.Collapsed;
		}

		[DynamicWindowsRuntimeCast(typeof(AppBarSeparator))]
		internal static void UpdateCommandBarSeparatorVisibility(IList<ICommandBarElement> commands)
		{
			bool prevSep = true;
			AppBarSeparator? last = null;

			for (int i = 0; i < commands.Count; i++)
			{
				if (commands[i] is AppBarSeparator sep)
				{
					sep.Visibility = prevSep ? Visibility.Collapsed : Visibility.Visible;
					if (!prevSep) last = sep;
					prevSep = true;
				}
				else if (commands[i] is UIElement { Visibility: Visibility.Visible })
					prevSep = false;
			}

			if (last is not null && prevSep)
				last.Visibility = Visibility.Collapsed;
		}

		private void AttachContextFlyout(FrameworkElement button, string contextId, ToolbarItemSettingsEntry entry, int index)
		{
			var customize = new MenuFlyoutItem { Text = Strings.CustomizeToolbar.GetLocalizedResource() };
			customize.Click += (_, _) => Commands.CustomizeToolbar.Execute(null);
			var unpin = new MenuFlyoutItem { Text = Strings.Unpin.GetLocalizedResource() };
			unpin.Click += (_, _) => UnpinToolbarItem(contextId, index, entry);
			button.ContextFlyout = new MenuFlyout { Items = { customize, unpin } };
		}

		private void UnpinToolbarItem(string contextId, int index, ToolbarItemSettingsEntry entry)
		{
			var items = ToolbarDefaultsTemplate.ResolveToolbarItemsByContext(UserSettingsService.AppearanceSettingsService);
			if (!items.TryGetValue(contextId, out var list) || (uint)index >= (uint)list.Count)
				return;

			var target = list[index];
			if ((!string.IsNullOrEmpty(entry.CommandCode) && entry.CommandCode == target.CommandCode)
				|| (!string.IsNullOrEmpty(entry.CommandGroup) && entry.CommandGroup == target.CommandGroup))
			{
				list.RemoveAt(index);
				UserSettingsService.AppearanceSettingsService.CustomToolbarItems = items;
			}
		}

		private async Task PopulateGroupFlyoutAsync(MenuFlyout flyout, CommandGroup group)
		{
			flyout.Items.Clear();

			if (group is OpenWithCommandGroup)
			{
				await PopulateOpenWithFlyoutAsync(flyout);
				return;
			}

			foreach (var code in group.Commands)
				if (Commands[code] is { Code: not CommandCodes.None } cmd)
					flyout.Items.Add(CreateGroupMenuItem(cmd));

			if (group is NewItemCommandGroup && ViewModel?.InstanceViewModel.CanCreateFileInPage == true
				&& addItemService.GetEntries() is { Count: > 0 } entries)
			{
				flyout.Items.Add(new MenuFlyoutSeparator());
				var fmt = $"D{entries.Count.ToString().Length}";
				for (int i = 0; i < entries.Count; i++)
				{
					var item = await CreateShellNewEntryMenuItemAsync(entries[i]);
					item.AccessKey = (i + 1).ToString(fmt);
					item.Command = ViewModel!.CreateNewFileCommand;
					item.CommandParameter = entries[i];
					flyout.Items.Add(item);
				}
			}
		}

		private async Task PopulateOpenWithFlyoutAsync(MenuFlyout flyout)
		{
			var requestId = ++openWithFlyoutRequestId;

			flyout.Items.Add(new MenuFlyoutItem
			{
				Text = Strings.Loading.GetLocalizedResource(),
				IsEnabled = false,
			});

			openWithMenu?.Dispose();
			openWithMenu = null;

			OpenWithMenu? loadedOpenWithMenu = null;
			if (PageContext.SelectedItems.Count is 1 && PageContext.SelectedItem?.ItemPath is string path)
				loadedOpenWithMenu = await OpenWithMenu.GetForFileAsync(path);

			if (requestId != openWithFlyoutRequestId)
			{
				loadedOpenWithMenu?.Dispose();
				return;
			}

			openWithMenu = loadedOpenWithMenu;

			flyout.Items.Clear();

			if (openWithMenu is not null)
			{
				foreach (var item in openWithMenu.Items.Where(x => x.Type is MENU_ITEM_TYPE.MFT_STRING && !string.IsNullOrWhiteSpace(x.Label)))
					flyout.Items.Add(await CreateOpenWithMenuItemAsync(openWithMenu, item));
			}

			if (flyout.Items.Count == 0)
				flyout.Items.Add(CreateChooseAnotherAppMenuItem());
		}

		private static async Task<MenuFlyoutItem> CreateOpenWithMenuItemAsync(OpenWithMenu menu, Win32ContextMenuItem entry)
		{
			MenuFlyoutItem item;
			if (entry.Icon is { Length: > 0 })
			{
				using var ms = new MemoryStream(entry.Icon);
				var image = new BitmapImage();
				await image.SetSourceAsync(ms.AsRandomAccessStream());
				item = new MenuFlyoutItemWithImage { BitmapIcon = image };
			}
			else
			{
				item = new MenuFlyoutItem();
			}

			item.Text = entry.Label;
			item.Command = new AsyncRelayCommand(async () => await menu.InvokeItem(entry.ID));

			return item;
		}

		private MenuFlyoutItem CreateChooseAnotherAppMenuItem()
		{
			var cmd = Commands[CommandCodes.OpenItemWithApplicationPicker];

			var item = new MenuFlyoutItem
			{
				Text = Strings.ChooseAnotherApp.GetLocalizedResource(),
				Command = cmd,
				Visibility = cmd.IsExecutable ? Visibility.Visible : Visibility.Collapsed,
			};

			if (!string.IsNullOrEmpty(cmd.AutomationId))
				AutomationProperties.SetAutomationId(item, cmd.AutomationId);

			return item;
		}

		private static async Task<MenuFlyoutItem> CreateShellNewEntryMenuItemAsync(ShellNewEntry entry)
		{
			if (entry.IconData is { Length: > 0 })
			{
				using var ms = new MemoryStream(entry.IconData);
				var image = new BitmapImage();
				await image.SetSourceAsync(ms.AsRandomAccessStream());
				return new MenuFlyoutItemWithImage { Text = entry.Name, BitmapIcon = image };
			}
			return new MenuFlyoutItem { Text = entry.Name, Icon = new FontIcon { Glyph = "\xE7C3" } };
		}

		private static MenuFlyoutItem CreateGroupMenuItem(IRichCommand cmd)
		{
			var item = new MenuFlyoutItem
			{
				Text = cmd.Label,
				Command = cmd,
				Visibility = cmd.IsExecutable ? Visibility.Visible : Visibility.Collapsed,
				Icon = cmd.Glyph.ToOverflowIcon() ?? cmd.Glyph.ToFontIcon(),
			};
			if (!string.IsNullOrWhiteSpace(cmd.AccessKey)) item.AccessKey = cmd.AccessKey;
			if (cmd.HotKeyText is string hk) item.KeyboardAcceleratorTextOverride = hk;
			if (!string.IsNullOrEmpty(cmd.AutomationId)) AutomationProperties.SetAutomationId(item, cmd.AutomationId);
			return item;
		}

		private void SortMenu_Opening(object sender, object e)
		{
			if (ViewModel?.InstanceViewModel?.FolderSettings is not { } folderSettings)
				return;

			SetDirectionMenuItems(SortAscendingMenuItem, SortDescendingMenuItem, folderSettings.DirectorySortDirection);
			SetDirectionMenuItems(GroupAscendingMenuItem, GroupDescendingMenuItem, folderSettings.DirectoryGroupDirection);

			var shellViewModel = PageContext.ShellPage?.ShellViewModel;
			SetOptionMenuItems(SortByMenu, SortDirectionSeparator, ContentPageContextFlyoutFactory.GetSortMenuItems(folderSettings, shellViewModel, "ToolbarSortBy"));
			SetOptionMenuItems(GroupByMenu, GroupDirectionSeparator, ContentPageContextFlyoutFactory.GetGroupMenuItems(folderSettings, shellViewModel, "ToolbarGroupBy"));
		}

		private static void SetDirectionMenuItems(RadioMenuFlyoutItem ascending, RadioMenuFlyoutItem descending, SortDirection direction)
		{
			// Unchecks the other item before checking the current one
			var isAscending = direction is SortDirection.Ascending;
			(isAscending ? descending : ascending).IsChecked = false;
			(isAscending ? ascending : descending).IsChecked = true;
		}

		private static void SetOptionMenuItems(MenuFlyoutSubItem menu, MenuFlyoutSeparator end, List<ContextMenuFlyoutItemViewModel> items)
		{
			for (var index = menu.Items.IndexOf(end) - 1; index >= 0; index--)
				menu.Items.RemoveAt(index);

			var elements = ContextFlyoutModelToElementHelper.GetMenuFlyoutItemsFromModel(items) ?? [];
			for (var index = 0; index < elements.Count; index++)
				menu.Items.Insert(index, elements[index]);
		}

		[DynamicWindowsRuntimeCast(typeof(MenuFlyoutSubItem))]
		[DynamicWindowsRuntimeCast(typeof(MenuFlyoutSeparator))]
		private void SortGroup_AccessKeyInvoked(UIElement sender, AccessKeyInvokedEventArgs args)
		{
			if (sender is not MenuFlyoutSubItem menu) return;
			var directionSeparator = menu == SortByMenu ? SortDirectionSeparator : GroupDirectionSeparator;
			var items = menu.Items.TakeWhile(i => i != directionSeparator).Where(i => i is not MenuFlyoutSeparator && i.IsEnabled).ToList();
			var fmt = $"D{items.Count.ToString().Length}";
			for (int i = 0; i < items.Count; i++)
				items[i].AccessKey = (i + 1).ToString(fmt);
		}

		private void AppBarButton_AccessKeyInvoked(UIElement sender, AccessKeyInvokedEventArgs args)
		{
			if (VisualTreeHelper.GetOpenPopupsForXamlRoot(MainWindow.Instance.Content.XamlRoot).Any())
				args.Handled = true;
		}

		private void LayoutButton_Click(object sender, RoutedEventArgs e)
			=> LayoutFlyout?.Hide();

		private void CustomizeToolbar_Click(object sender, RoutedEventArgs e)
			=> Commands.CustomizeToolbar.Execute(null);

		private static MindMapLayoutPage? MindMapPage
			=> Ioc.Default.GetRequiredService<IContentPageContext>().ShellPage?.SlimContentPage as MindMapLayoutPage;

		// The search belongs to one map, so the box always shows the search of the mind map page that is active.
		// The tool group is built again whenever the mind map is returned to, which is why the box syncs on load.
		private void MindMapSearchBox_Loaded(object sender, RoutedEventArgs e)
			=> SyncMindMapSearchBox();

		// Only what the user types counts: the box's text is also set from code
		private void MindMapSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
		{
			if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
				MindMapPage?.SetSearch(sender.Text);
		}

		// Enter goes to the next hit, Shift+Enter to the one before, and Escape empties the box and ends the search.
		// The preview event is the one that gets the Enter key: the box handles it itself before KeyDown is raised
		[DynamicWindowsRuntimeCast(typeof(AutoSuggestBox))]
		private void MindMapSearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == VirtualKey.Enter)
			{
				e.Handled = true;

				var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
				MindMapPage?.NextSearchHit(shift);
			}
			else if (e.Key == VirtualKey.Escape && sender is AutoSuggestBox box)
			{
				e.Handled = true;
				box.Text = string.Empty;

				// Setting the text raises TextChanged as a programmatic change, which its handler leaves alone
				MindMapPage?.SetSearch(string.Empty);
			}
		}

		// Another tab or pane became active: the changes of its shell page are the ones to watch from now on
		private void PageContext_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(IContentPageContext.ShellPage))
				return;

			WatchShellPage(PageContext.ShellPage);
			SyncMindMapSearchBox();
		}

		// The active shell page shows another page, such as the map of another folder, whose search the box shows from now on
		private void ShellPage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(IShellPage.SlimContentPage))
				SyncMindMapSearchBox();
		}

		// Starts or stops taking the content page changes of a shell page
		private void WatchShellPage(IShellPage? shellPage)
		{
			if (ReferenceEquals(watchedShellPage, shellPage))
				return;

			if (watchedShellPage is not null)
				watchedShellPage.PropertyChanged -= ShellPage_PropertyChanged;

			watchedShellPage = shellPage;

			if (watchedShellPage is not null)
				watchedShellPage.PropertyChanged += ShellPage_PropertyChanged;
		}

		// Brings the box in line with the search of the active mind map page. Setting the text raises TextChanged as
		// a programmatic change, which its handler leaves alone.
		private void SyncMindMapSearchBox()
		{
			if (MindMapSearchBox is not { } box)
				return;

			var query = MindMapPage?.SearchQuery ?? string.Empty;

			if (box.Text != query)
				box.Text = query;
		}

		// The structure and the theme of the mind map. The items carry the name of the value
		// they set, and the menu that opens shows the value the settings hold.
		private void MindMapStructureMenu_Opening(object sender, object e)
			=> CheckMenuItems(sender, UserSettingsService.LayoutSettingsService.MindMapStructure.ToString());

		private void MindMapThemeMenu_Opening(object sender, object e)
			=> CheckMenuItems(sender, UserSettingsService.LayoutSettingsService.MindMapThemePreset.ToString());

		private void MindMapStructureItem_Click(object sender, RoutedEventArgs e)
		{
			if (sender is RadioMenuFlyoutItem { Tag: string tag } && Enum.TryParse<MindMapStructure>(tag, out var structure))
				UserSettingsService.LayoutSettingsService.MindMapStructure = structure;
		}

		private void MindMapThemeItem_Click(object sender, RoutedEventArgs e)
		{
			if (sender is RadioMenuFlyoutItem { Tag: string tag } && Enum.TryParse<MindMapThemePreset>(tag, out var preset))
				UserSettingsService.LayoutSettingsService.MindMapThemePreset = preset;
		}

		// The settings of the structures of the mind map, in one flyout. A box lists the choices of its setting
		// and shows the value the settings hold. The choices of the flow and the placement follow the way the
		// axis runs, so they are shown again when the orientation changes.
		private void MindMapSettingsFlyout_Opening(object sender, object e)
		{
			var settings = UserSettingsService.LayoutSettingsService;
			var orientation = settings.MindMapTimelineOrientation;

			ShowChoices(MindMapTimeAxisBox, MindMapToolbar.TimeAxisChoices, (int)settings.MindMapTimeAxis);
			ShowChoices(MindMapTimelineOrientationBox, MindMapToolbar.OrientationChoices, (int)orientation);
			ShowChoices(MindMapTimelineFlowBox, MindMapToolbar.FlowChoices(orientation), (int)settings.MindMapTimelineFlow);
			ShowChoices(MindMapTimelinePlacementBox, MindMapToolbar.PlacementChoices(orientation), (int)settings.MindMapTimelinePlacement);
			ShowChoices(MindMapDirectionBox, MindMapToolbar.DirectionChoices, (int)settings.MindMapDirection);

			var supported = MindMapPropertySettings.Supports(settings.MindMapStructure);
			MindMapPropertiesButton.IsEnabled = supported;
			MindMapPropertiesButton.Content = string.Format(Strings.MindMapPropertiesCount.GetLocalizedResource(), MindMapPropertySettings.Decode(settings.MindMapProperties).Count);
			MindMapPropertiesUnavailable.Visibility = supported ? Visibility.Collapsed : Visibility.Visible;
		}

		private void MindMapPropertiesButton_Click(object sender, RoutedEventArgs e)
		{
			MindMapSettingsButton.Flyout?.Hide();
			ColumnCustomizationWindow.Show(new MindMapPropertiesViewModel(UserSettingsService.LayoutSettingsService, PageContext.ShellPage?.ShellViewModel?.WorkingDirectory));
		}

		// The box shows the text of each choice. A box that gets its items loses its selection first; a value
		// the choices no longer have leaves it empty
		private static void ShowChoices(ComboBox box, IReadOnlyList<string> choices, int selected)
		{
			box.ItemsSource = choices.Select(choice => choice.GetLocalizedResource()).ToArray();

			if (selected >= 0 && selected < choices.Count)
				box.SelectedIndex = selected;
		}

		private void MindMapTimeAxisBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var settings = UserSettingsService.LayoutSettingsService;

			SetSetting(MindMapTimeAxisBox, MindMapToolbar.TimeAxisChoices, settings.MindMapTimeAxis, value => settings.MindMapTimeAxis = value);
		}

		private void MindMapTimelineOrientationBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var settings = UserSettingsService.LayoutSettingsService;

			if (!SetSetting(MindMapTimelineOrientationBox, MindMapToolbar.OrientationChoices, settings.MindMapTimelineOrientation, value => settings.MindMapTimelineOrientation = value))
				return;

			// The flow and the placement name their choices by the way the axis runs
			ShowChoices(MindMapTimelineFlowBox, MindMapToolbar.FlowChoices(settings.MindMapTimelineOrientation), (int)settings.MindMapTimelineFlow);
			ShowChoices(MindMapTimelinePlacementBox, MindMapToolbar.PlacementChoices(settings.MindMapTimelineOrientation), (int)settings.MindMapTimelinePlacement);
		}

		private void MindMapTimelineFlowBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var settings = UserSettingsService.LayoutSettingsService;

			SetSetting(MindMapTimelineFlowBox, MindMapToolbar.FlowChoices(settings.MindMapTimelineOrientation), settings.MindMapTimelineFlow, value => settings.MindMapTimelineFlow = value);
		}

		private void MindMapTimelinePlacementBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var settings = UserSettingsService.LayoutSettingsService;

			SetSetting(MindMapTimelinePlacementBox, MindMapToolbar.PlacementChoices(settings.MindMapTimelineOrientation), settings.MindMapTimelinePlacement, value => settings.MindMapTimelinePlacement = value);
		}

		private void MindMapDirectionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var settings = UserSettingsService.LayoutSettingsService;

			SetSetting(MindMapDirectionBox, MindMapToolbar.DirectionChoices, settings.MindMapDirection, value => settings.MindMapDirection = value);
		}

		// Sets the setting to the choice of its box once the user picks one the settings do not hold. Showing
		// the choices as the flyout opens selects the value they hold already, which is nothing to set.
		private static bool SetSetting<T>(ComboBox box, IReadOnlyList<string> choices, T current, Action<T> set)
			where T : struct, Enum
		{
			if (MindMapToolbar.ValueAt<T>(choices, box.SelectedIndex) is not { } value || value.Equals(current))
				return false;

			set(value);

			return true;
		}

		// The mind map offers the file list in its own export menu, so the base bar keeps its button to the other layouts
		private bool ShowsFileListExport(bool isNotHome, bool isMindMapLayout)
			=> MindMapToolbar.ShowsFileListExport(isNotHome, isMindMapLayout);

		// Checks the item of a menu whose tag is the value the settings hold
		private static void CheckMenuItems(object sender, string value)
		{
			if (sender is not MenuFlyout menu)
				return;

			foreach (var item in menu.Items)
			{
				if (item is RadioMenuFlyoutItem radio)
					radio.IsChecked = radio.Tag is string tag && tag == value;
			}
		}
	}
}
