// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using Files.App.Actions;
using Files.App.Controls;
using Files.App.Utils.Serialization.Implementation;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Storage;
using Windows.UI.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using WinRT;
using GridSplitter = Files.App.Controls.GridSplitter;
using VirtualKey = Windows.System.VirtualKey;

namespace Files.App.Views
{
	public sealed partial class MainPage : Page
	{
		private IGeneralSettingsService generalSettingsService { get; } = Ioc.Default.GetRequiredService<IGeneralSettingsService>();
		private readonly IContentPageContext ContentPageContext = Ioc.Default.GetRequiredService<IContentPageContext>();
		public IUserSettingsService UserSettingsService { get; }
		private readonly IWindowContext WindowContext = Ioc.Default.GetRequiredService<IWindowContext>();
		private readonly ICommandManager Commands = Ioc.Default.GetRequiredService<ICommandManager>();
		public SidebarViewModel SidebarAdaptiveViewModel { get; }
		public MainPageViewModel ViewModel { get; }

		private const int HTCAPTION = 2;

		private static readonly InputSystemCursor SizeWestEastCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
		private static readonly InputSystemCursor SizeNorthSouthCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);

		private bool keyReleased = true;
		private bool isDeferredInitializationPending;

		internal bool IsDeferredInitializationPending => isDeferredInitializationPending;

		internal void StartDeferredInitialization(object? parameter)
		{
			if (!isDeferredInitializationPending)
				return;

			isDeferredInitializationPending = false;
			if (PerformanceTrace.IsEnabled)
				LayoutUpdated += MainPage_TraceLayoutUpdated;
			_ = ViewModel.StartDeferredInitializationAsync(parameter);
		}

		private int _traceLayoutCount;

		private void MainPage_TraceLayoutUpdated(object? sender, object e)
		{
			if (++_traceLayoutCount > 12)
			{
				LayoutUpdated -= MainPage_TraceLayoutUpdated;
				return;
			}

			PerformanceTrace.Mark($"mainpage-layout-{_traceLayoutCount}");
		}

		private DispatcherQueueTimer _updateDateDisplayTimer;
		private WindowMessageMonitor? _titleBarMessageMonitor;
		private IDisposable? _dragRegionSubscription;

		private readonly Dictionary<TabBarItem, double> _sidebarScrollByTab = new();
		private TabBarItem? _previousSidebarTab;
		private string? _appliedPanePositionState;
		private (bool IsInfoPaneRealized, PreviewPaneLayout Layout, double VerticalSizePx, double HorizontalSizePx, bool ShouldPreviewPaneBeActive)? _appliedPaneLayoutInputs;

		// Pane size settings accumulate locally while the window is resized and are written once it settles
		private static readonly TimeSpan PaneSizeWriteDebounceInterval = TimeSpan.FromMilliseconds(300);
		private DispatcherQueueTimer _paneSizeWriteDebounceTimer;
		private double? _pendingVerticalSizePx;
		private double? _pendingHorizontalSizePx;

		// Pending values shadow the persisted settings while a debounced resize is in flight
		private double EffectiveVerticalSizePx => _pendingVerticalSizePx ?? UserSettingsService.InfoPaneSettingsService.VerticalSizePx;
		private double EffectiveHorizontalSizePx => _pendingHorizontalSizePx ?? UserSettingsService.InfoPaneSettingsService.HorizontalSizePx;

		// Updates the settings dialog while it is open
		private static Action? updateInvalidSettingsPrompt;
		private int settingsReloads;
		private bool isInvalidSettingsPromptPending;
		private Dictionary<string, long> invalidSettingLines = [];

		[DynamicWindowsRuntimeCast(typeof(MenuFlyout))]
		public MainPage()
		{
			PerformanceTrace.Mark("mainpage-ctor-start");
			InitializeComponent();
			PerformanceTrace.Mark("mainpage-xaml-ready");

			// Dependency Injection
			UserSettingsService = Ioc.Default.GetRequiredService<IUserSettingsService>();
			PerformanceTrace.Mark("mainpage-settings-ready");
			SidebarAdaptiveViewModel = Ioc.Default.GetRequiredService<SidebarViewModel>();
			SidebarAdaptiveViewModel.PaneFlyout = (MenuFlyout)Resources["SidebarContextMenu"];
			ViewModel = Ioc.Default.GetRequiredService<MainPageViewModel>();
			PerformanceTrace.Mark("mainpage-vm-ready");

			if (AppLanguageHelper.IsPreferredLanguageRtl)
			{
				Win32Helper.EnableRtlLayout(MainWindow.Instance.WindowHandle);
				FlowDirection = FlowDirection.RightToLeft;
			}

			// The singleton sources outlive this page; subscriptions are paired so they can be
			// detached when the frame discards or caches the page tree (M5 retention fix)
			AttachToSingletonEvents();

			_updateDateDisplayTimer = DispatcherQueue.CreateTimer();
			_updateDateDisplayTimer.Interval = TimeSpan.FromSeconds(1);
			_updateDateDisplayTimer.Tick += UpdateDateDisplayTimer_Tick;
			_paneSizeWriteDebounceTimer = DispatcherQueue.CreateTimer();
			_paneSizeWriteDebounceTimer.Interval = PaneSizeWriteDebounceInterval;
			_paneSizeWriteDebounceTimer.IsRepeating = false;
			_paneSizeWriteDebounceTimer.Tick += (_, _) => FlushPendingPaneSizeWrite();

			App.AppModel.PropertyChanged += AppModel_PropertyChanged;
			MainWindow.Instance.VisibilityChanged += MainWindow_VisibilityChanged;

			ApplySidebarWidthState();

			// Realize the navigation controls before the first measure pass.
			FindName(nameof(InnerNavigationToolbar));
			FindName(nameof(TabControl));
			FindName(nameof(NavToolbar));
			PerformanceTrace.Mark("mainpage-ctor-end");
		}

		private void AttachToSingletonEvents()
		{
			SingletonEventPair.Attach(ViewModel, ViewModel_PropertyChanged);
			UserSettingsService.OnSettingChangedEvent -= UserSettingsService_OnSettingChangedEvent;
			UserSettingsService.OnSettingChangedEvent += UserSettingsService_OnSettingChangedEvent;
			SingletonEventPair.Attach(ContentPageContext, ContentPageContext_PropertyChanged);
			SingletonEventPair.Attach(App.AppModel, AppModel_PropertyChanged);
#if DISTRIBUTION_MSIX
			ServerSettingsDatabase.Reloaded -= ServerSettingsDatabase_Reloaded;
			ServerSettingsDatabase.Reloaded += ServerSettingsDatabase_Reloaded;
#endif
			BaseJsonSettings.InvalidValueFound -= QueueInvalidSettingsPrompt;
			BaseJsonSettings.InvalidValueFound += QueueInvalidSettingsPrompt;
			UIHelpers.PropertyChanged -= UIHelpers_PropertyChanged;
			UIHelpers.PropertyChanged += UIHelpers_PropertyChanged;
		}

		private void DetachFromSingletonEvents()
		{
			App.Logger.LogInformation("MainPage: detaching from singleton event sources");

			SingletonEventPair.Detach(ViewModel, ViewModel_PropertyChanged);
			UserSettingsService.OnSettingChangedEvent -= UserSettingsService_OnSettingChangedEvent;
			SingletonEventPair.Detach(ContentPageContext, ContentPageContext_PropertyChanged);
			SingletonEventPair.Detach(App.AppModel, AppModel_PropertyChanged);
#if DISTRIBUTION_MSIX
			ServerSettingsDatabase.Reloaded -= ServerSettingsDatabase_Reloaded;
#endif
			BaseJsonSettings.InvalidValueFound -= QueueInvalidSettingsPrompt;
			UIHelpers.PropertyChanged -= UIHelpers_PropertyChanged;

			// Release the singleton VM's references to this page's tab bar so a discarded tree is collectable
			TabControl.DragArea.SizeChanged -= TabControl_SizeChanged;
			TabControl.SizeChanged -= TabControl_SizeChanged;
			TabControl.CurrentInstanceChanged -= MultitaskingControl_CurrentInstanceChanged;
			if (ReferenceEquals(ViewModel.MultitaskingControl, TabControl))
				ViewModel.MultitaskingControl = null;
			ViewModel.MultitaskingControls.Remove(TabControl);
		}

		private void NumberedTabKeyboardAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
		{
			var command = ViewModel.NavigateToNumberedTabKeyboardAcceleratorCommand;
			if (command.CanExecute(e))
				command.Execute(e);
		}

		private async Task AppRunningAsAdminPromptAsync()
		{
			// Queued at page load; the window can already be closed when this runs.
			if (App.AppModel.IsMainWindowClosed)
				return;

			var runningAsAdminPrompt = new ContentDialog
			{
				Title = Strings.FilesRunningAsAdmin.ToLocalized(),
				Content = Strings.FilesRunningAsAdminContent.ToLocalized(),
				PrimaryButtonText = "Ok".ToLocalized(),
				SecondaryButtonText = Strings.DontShowAgain.ToLocalized()
			};

			var result = await SetContentDialogRoot(runningAsAdminPrompt).TryShowAsync();

			if (result == ContentDialogResult.Secondary)
				UserSettingsService.ApplicationSettingsService.ShowRunningAsAdminPrompt = false;
		}

		// The settings are checked again once the file has stopped changing and the app has loaded it
		private void ServerSettingsDatabase_Reloaded()
		{
			// The page can't queue work once the window is closing
			if (App.AppModel.IsMainWindowClosed)
				return;

			DispatcherQueue.TryEnqueue(async () =>
			{
				var reload = ++settingsReloads;
				await Task.Delay(500);
				if (reload != settingsReloads)
					return;

				SafetyExtensions.IgnoreExceptions(BaseJsonSettings.UpdateInvalidValues, App.Logger);
				await SafetyExtensions.IgnoreExceptions(InvalidSettingsPromptAsync, App.Logger);
			});
		}

		// Invalid values are found on the thread that reads the setting
		private void QueueInvalidSettingsPrompt()
		{
			if (App.AppModel.IsMainWindowClosed)
				return;

			DispatcherQueue?.TryEnqueue(async () => await SafetyExtensions.IgnoreExceptions(InvalidSettingsPromptAsync, App.Logger));
		}

		// The dialog can't be shown while another one is open
		private void UIHelpers_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is not nameof(UIHelpers.CanShowDialog) || !UIHelpers.CanShowDialog || !isInvalidSettingsPromptPending)
				return;

			isInvalidSettingsPromptPending = false;
			QueueInvalidSettingsPrompt();
		}

		// Settings that can't be loaded are not written to until the user chooses what to do
		private async Task InvalidSettingsPromptAsync()
		{
			invalidSettingLines = await Task.Run(GetInvalidSettingLines);

			// One dialog is shown at a time, and the one that is open is updated
			if (updateInvalidSettingsPrompt is not null)
			{
				updateInvalidSettingsPrompt();
				return;
			}

			var fileName = Constants.LocalSettings.UserSettingsFileName;
			var isOpened = false;
			var isClosedByUser = true;
			var prompt = new ContentDialog
			{
				CloseButtonText = Strings.CloseApp.ToLocalized(),
				DefaultButton = ContentDialogButton.Primary
			};

			if (!IsLoaded || !UpdatePrompt())
				return;

			// The dialog stays open until the settings can be loaded, whether they are reset or fixed in the file
			prompt.Opened += (_, _) => isOpened = true;
			prompt.PrimaryButtonClick += async (_, args) =>
			{
				args.Cancel = true;
				await SafetyExtensions.IgnoreExceptions(() => Actions.OpenSettingsFileAction.OpenAsync(fileName), App.Logger);
			};
			prompt.SecondaryButtonClick += (_, args) =>
			{
				args.Cancel = true;
				SafetyExtensions.IgnoreExceptions(() => Server.SettingsService.ResetSettings(fileName), App.Logger);
			};

			updateInvalidSettingsPrompt = () =>
			{
				if (UpdatePrompt())
					return;

				isClosedByUser = false;
				prompt.Hide();
			};

			try
			{
				await SetContentDialogRoot(prompt).TryShowAsync();
			}
			finally
			{
				updateInvalidSettingsPrompt = null;
			}

			// The dialog isn't opened when another one is open, so it's shown once that one closes
			isInvalidSettingsPromptPending = !isOpened;
			if (isOpened && isClosedByUser)
				MainWindow.Instance.Close();

			// Shows what can't be loaded, and returns false when everything can
			bool UpdatePrompt()
			{
				string description = Strings.InvalidSettingsDescription.ToLocalized(), resetText = Strings.ResetAllSettings, openText = Strings.OpenSettingsFile;
				fileName = Constants.LocalSettings.UserSettingsFileName;

				if (string.IsNullOrEmpty(Server.SettingsService.GetSettingsReadError(fileName)))
				{
					if (!string.IsNullOrEmpty(Server.SettingsService.GetSettingsReadError(Constants.LocalSettings.FileTagSettingsFileName)))
						(fileName, description, resetText, openText) = (Constants.LocalSettings.FileTagSettingsFileName, Strings.InvalidTagsDescription.ToLocalized(), Strings.ResetAllTags, Strings.OpenTagsFile);
					else if (BaseJsonSettings.InvalidValues.IsEmpty)
						return false;
					else
						description += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, BaseJsonSettings.InvalidValues.Keys.OrderBy(x => invalidSettingLines.GetValueOrDefault(x)).Select(WithLine));
				}

				if (invalidSettingLines.ContainsKey(fileName))
					description += Environment.NewLine + Environment.NewLine + WithLine(fileName);

				prompt.Title = Strings.InvalidSettings.ToLocalized();
				prompt.Content = description;
				prompt.PrimaryButtonText = openText.ToLocalized();
				prompt.SecondaryButtonText = resetText.ToLocalized();
				return true;
			}

			string WithLine(string name)
				=> invalidSettingLines.TryGetValue(name, out var line) ? string.Format(Strings.InvalidSettingLine.ToLocalized(), name, line) : name;
		}

		// Gets the line of each invalid setting, and the line of the error for a file that can't be read
		private static Dictionary<string, long> GetInvalidSettingLines()
		{
			var lines = new Dictionary<string, long>();
			var folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, Constants.LocalSettings.SettingsFolderName);

			foreach (var fileName in (string[])[Constants.LocalSettings.UserSettingsFileName, Constants.LocalSettings.FileTagSettingsFileName])
			{
				try
				{
					// Share write and delete so the settings server can replace the file during the read
					using var stream = new FileStream(Path.Combine(folder, fileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
					var buffer = new byte[stream.Length];
					ReadOnlySpan<byte> json = buffer.AsSpan(0, stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false));
					if (json.StartsWith(Encoding.UTF8.Preamble))
						json = json[Encoding.UTF8.Preamble.Length..];

					var reader = new Utf8JsonReader(json);
					while (reader.Read())
					{
						if (reader.TokenType is JsonTokenType.PropertyName && reader.CurrentDepth is 1 && fileName == Constants.LocalSettings.UserSettingsFileName && reader.GetString() is { } name && BaseJsonSettings.InvalidValues.ContainsKey(name))
							lines[name] = json[..(int)reader.TokenStartIndex].Count((byte)'\n') + 1;
					}
				}
				catch (JsonException ex)
				{
					lines[fileName] = (ex.LineNumber ?? 0) + 1;
				}
				catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
				{
					// Missing files have no lines to report
				}
				catch (Exception ex)
				{
					App.Logger.LogWarning(ex, "Could not find the lines of the invalid settings.");
				}
			}

			return lines;
		}

		// WINUI3
		private ContentDialog SetContentDialogRoot(ContentDialog contentDialog)
		{
			if (ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 8))
				contentDialog.XamlRoot = MainWindow.Instance.Content.XamlRoot;

			return contentDialog;
		}

		private void UserSettingsService_OnSettingChangedEvent(object? sender, SettingChangedEventArgs e)
		{
			switch (e.SettingName)
			{
				case nameof(IInfoPaneSettingsService.IsInfoPaneEnabled):
					LoadPaneChanged();
					break;
				case nameof(IInfoPaneSettingsService.Layout):
					UpdatePositioning();
					break;
				case nameof(IAppearanceSettingsService.SidebarWidth):
					ApplySidebarWidthState();
					break;
			}
		}

		private void HorizontalMultitaskingControl_Loaded(object sender, RoutedEventArgs e)
		{
			PerformanceTrace.Mark("tabbar-loaded");
			AttachToTabBarEvents();
		}

		internal BatchRenameOverlayPresenter? EnsureBatchRenameOverlay()
		{
			if (BatchRenameOverlay is null)
			{
				FindName(nameof(BatchRenameOverlay));
				if (BatchRenameOverlay is null)
					return null;
			}

			return BatchRenameOverlay;
		}

		// Attached from two points: OnNavigatedTo closes the window where tab restoration raises
		// CurrentInstanceChanged before the deferred TabBar enters the tree (its Loaded runs at
		// the layout pass), and the Loaded handler covers repeated loads of a cached page.
		// Every pairing and the ReferenceEquals takeover guard is idempotent under either order.
		private void AttachToTabBarEvents()
		{
			TabControl.DragArea.SizeChanged -= TabControl_SizeChanged;
			TabControl.DragArea.SizeChanged += TabControl_SizeChanged;
			TabControl.SizeChanged -= TabControl_SizeChanged;
			TabControl.SizeChanged += TabControl_SizeChanged;

			// Take over the singleton VM's tab bar reference so a previous page's tree is not pinned by it
			if (!ReferenceEquals(ViewModel.MultitaskingControl, TabControl))
			{
				ViewModel.MultitaskingControl = TabControl;
				ViewModel.MultitaskingControls.RemoveAll(control => !ReferenceEquals(control, TabControl));
			}

			if (!ViewModel.MultitaskingControls.Contains(TabControl))
				ViewModel.MultitaskingControls.Add(TabControl);

			TabControl.CurrentInstanceChanged -= MultitaskingControl_CurrentInstanceChanged;
			TabControl.CurrentInstanceChanged += MultitaskingControl_CurrentInstanceChanged;
		}

		private void TabControl_SizeChanged(object sender, SizeChangedEventArgs e)
		{
			MainWindow.Instance.RaiseSetTitleBarDragRegion(SetTitleBarDragRegion);
		}

		private int SetTitleBarDragRegion(InputNonClientPointerSource source, SizeInt32 size, double scaleFactor, Func<UIElement, RectInt32?, RectInt32> getScaledRect)
		{
			if (TabControl is null)
				return -1;

			var height = (int)TabControl.ActualHeight;
			source.SetRegionRects(NonClientRegionKind.Passthrough, [getScaledRect(this, new RectInt32(0, 0, (int)(TabControl.ActualWidth + TabControl.Margin.Left - TabControl.DragArea.ActualWidth), height))]);
			AttachTitleBarMessageMonitor();
			return height;
		}

		// Caption regions live in a dedicated child window
		private void AttachTitleBarMessageMonitor()
		{
			if (_titleBarMessageMonitor is not null)
				return;

			var titleBarHwnd = PInvoke.FindWindowEx(new(MainWindow.Instance.WindowHandle), HWND.Null, "InputNonClientPointerSource", null);
			if (titleBarHwnd.IsNull)
				return;

			_titleBarMessageMonitor = new WindowMessageMonitor(titleBarHwnd);
			_titleBarMessageMonitor.WindowMessageReceived += TitleBar_WindowMessageReceived;
		}

		private void TitleBar_WindowMessageReceived(object? sender, WindowMessageEventArgs e)
		{
			if (e.Message.MessageId is not (PInvoke.WM_NCMBUTTONDOWN or PInvoke.WM_NCMBUTTONDBLCLK) ||
				(int)e.Message.WParam != HTCAPTION || TabControl is null)
				return;

			// Deferred because this runs inside the window procedure
			DispatcherQueue.TryEnqueue(async () => await Commands.NewTab.ExecuteAsync());

			e.Result = 0;
			e.Handled = true;
		}

		public void TabItemContent_ContentChanged(object? sender, TabBarItemParameter e)
		{
			if (SidebarAdaptiveViewModel.PaneHolder is null)
				return;

			var paneArgs = e.NavigationParameter as PaneNavigationArguments;
			SidebarAdaptiveViewModel.UpdateSidebarSelectedItemFromArgs(SidebarAdaptiveViewModel.PaneHolder.IsLeftPaneActive ?
				paneArgs?.LeftPaneNavPathParam : paneArgs?.RightPaneNavPathParam);

			LoadPaneChanged();
			UpdateNavToolbarProperties();

			// Save the updated tab list
			AppLifecycleHelper.SaveSessionTabs();
		}


		public async void MultitaskingControl_CurrentInstanceChanged(object? sender, CurrentInstanceChangedEventArgs e)
		{
			// Add null check for the event args and CurrentInstance
			if (e?.CurrentInstance == null)
				return;

			// Safely unsubscribe from previous instance
			if (SidebarAdaptiveViewModel?.PaneHolder is not null)
				SidebarAdaptiveViewModel.PaneHolder.PropertyChanged -= PaneHolder_PropertyChanged;

			var navArgs = e.CurrentInstance.TabBarItemParameter?.NavigationParameter;

			if (e.CurrentInstance is IShellPanesPage currentInstance && SidebarAdaptiveViewModel != null)
			{
				SidebarAdaptiveViewModel.PaneHolder = currentInstance;
				SidebarAdaptiveViewModel.PaneHolder.PropertyChanged += PaneHolder_PropertyChanged;
			}

			SidebarAdaptiveViewModel?.NotifyInstanceRelatedPropertiesChanged((navArgs as PaneNavigationArguments)?.LeftPaneNavPathParam);

			// Safely access nested properties with null checks
			var statusBarViewModel = SidebarAdaptiveViewModel?.PaneHolder?.ActivePaneOrColumn?.SlimContentPage?.StatusBarViewModel;
			if (statusBarViewModel is not null)
				statusBarViewModel.ShowLocals = true;

			UpdateNavToolbarProperties();
			LoadPaneChanged();

			e.CurrentInstance.ContentChanged -= TabItemContent_ContentChanged;
			e.CurrentInstance.ContentChanged += TabItemContent_ContentChanged;

			await NavigationHelpers.UpdateInstancePropertiesAsync(navArgs);

			// Focus the content of the selected tab item (this also avoids an issue where the Omnibar sometimes steals the focus)
			await Task.Delay(100);
			if (!App.AppModel.IsMainWindowClosed && ContentPageContext?.ShellPage?.PaneHolder != null)
				ContentPageContext.ShellPage.PaneHolder.FocusActivePane();
		}

		private void PaneHolder_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			SidebarAdaptiveViewModel.NotifyInstanceRelatedPropertiesChanged(SidebarAdaptiveViewModel.PaneHolder?.ActivePane?.TabBarItemParameter?.NavigationParameter?.ToString());
			UpdateNavToolbarProperties();
			LoadPaneChanged();
		}

		private void ContentPageContext_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.PageType))
				LoadPaneChanged();
		}

		private void UpdateNavToolbarProperties()
		{
			var toolbarViewModel = SidebarAdaptiveViewModel.PaneHolder?.ActivePaneOrColumn?.ToolbarViewModel;

			if (NavToolbar is not null)
				NavToolbar.ViewModel = toolbarViewModel;

			if (InnerNavigationToolbar is not null)
				InnerNavigationToolbar.ViewModel = toolbarViewModel;
		}

		protected override void OnNavigatedTo(NavigationEventArgs e)
		{
			// A cached page navigated to again must re-attach before tab restoration raises events
			AttachToSingletonEvents();
			AttachToTabBarEvents();

			if (e.Parameter is MainPageNavigationArguments { DeferInitialization: true })
			{
				isDeferredInitializationPending = true;
				return;
			}

			isDeferredInitializationPending = false;
			_ = ViewModel.OnNavigatedToAsync(e);
		}

		protected override void OnNavigatedFrom(NavigationEventArgs e)
		{
			FlushPendingPaneSizeWrite();
			_dragRegionSubscription?.Dispose();
			_dragRegionSubscription = null;
			DetachFromSingletonEvents();
			base.OnNavigatedFrom(e);
		}

		protected override async void OnPreviewKeyDown(KeyRoutedEventArgs e) => await OnPreviewKeyDownAsync(e);

		[DynamicWindowsRuntimeCast(typeof(DependencyObject))]
		[DynamicWindowsRuntimeCast(typeof(TextBlock))]
		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		private async Task OnPreviewKeyDownAsync(KeyRoutedEventArgs e)
		{
			base.OnPreviewKeyDown(e);

			switch (e.Key)
			{
				case VirtualKey.Menu:
				case VirtualKey.Control:
				case VirtualKey.Shift:
				case VirtualKey.LeftWindows:
				case VirtualKey.RightWindows:
					break;
				default:
					// The batch rename overlay handles its own keyboard (Ctrl+H, Esc, F2, Enter); while it
					// is open, global hotkeys — including the Ctrl+H show-hidden-items accelerator —
					// must not fire.
					if (BatchRenameOverlay?.IsOpen == true)
						break;

					var currentModifiers = HotKeyHelpers.GetCurrentKeyModifiers();
					HotKey hotKey = new((Keys)e.Key, currentModifiers);
					var source = e.OriginalSource as DependencyObject;

					// A textbox takes precedence over certain hotkeys.
					if (source?.FindAscendantOrSelf<TextBox>() is not null)
						break;

					// Execute command for hotkey
					var command = Commands[hotKey];

					// The "@" key depends on the active keyboard layout
					if (command.Code is CommandCodes.None && !Commands.GoToFolderAlias.IsCustomHotKeys && GoToFolderAliasAction.IsAtHotKey(hotKey))
						command = Commands.GoToFolderAlias;
					else if (command.Code is CommandCodes.GoToFolderAlias && !command.IsCustomHotKeys && !GoToFolderAliasAction.IsAtHotKey(hotKey))
						break;

					if (command.Code is CommandCodes.OpenItem && (source?.FindAscendantOrSelf<Omnibar>() is not null || source?.FindAscendantOrSelf<AppBarButton>() is not null))
						break;

					// Prevent ctrl + c from overriding copy in textblocks 					
					if (currentModifiers == KeyModifiers.Ctrl && e.Key is VirtualKey.C && (FrameworkElement)FocusManager.GetFocusedElement(MainWindow.Instance.Content.XamlRoot) is TextBlock)
						break;

					// A visible filter bar consumes Ctrl+Shift+F as "focus the filter editor"; the toolbar
					// toggle still hides it, and the hidden bar is shown by the command below.
					if (command.Code is CommandCodes.ToggleFilterHeader
						&& keyReleased
						&& ContentPageContext.ShellPage?.ShellViewModel is { ShowFilterHeader: true } shellViewModel)
					{
						keyReleased = false;
						e.Handled = true;
						shellViewModel.InvokeFocusFilterHeader();
					}
					else if (command.Code is not CommandCodes.None && keyReleased)
					{
						keyReleased = false;
						e.Handled = command.IsExecutable;

						// Opening several files from within the key event handler crashes, so only that command runs after the handler returns
						if (command.Code is CommandCodes.OpenItem)
							DispatcherQueue.TryEnqueue(async () => await command.ExecuteAsync());
						else
							await command.ExecuteAsync();
					}
					break;
			}
		}

		protected override void OnPreviewKeyUp(KeyRoutedEventArgs e)
		{
			base.OnPreviewKeyUp(e);

			switch (e.Key)
			{
				case VirtualKey.Menu:
				case VirtualKey.Control:
				case VirtualKey.Shift:
				case VirtualKey.LeftWindows:
				case VirtualKey.RightWindows:
					break;
				default:
					keyReleased = true;
					break;
			}
		}

		// A workaround for issue with OnPreviewKeyUp not being called when the hotkey displays a dialog
		protected override void OnLostFocus(RoutedEventArgs e)
		{
			base.OnLostFocus(e);

			keyReleased = true;
		}

		private void Page_Loaded(object sender, RoutedEventArgs e)
		{
			PerformanceTrace.Mark("mainpage-loaded-start");
			ViewModel.OnPageLoaded();

			// Loaded can fire again for a cached page; re-attach and re-apply settings-driven
			// state that may have changed while the page was detached
			AttachToSingletonEvents();
			ApplySidebarWidthState();

			// The frame can re-create this page, so keep the subscription idempotent and detachable
			_dragRegionSubscription?.Dispose();
			_dragRegionSubscription = MainWindow.Instance.RegisterTitleBarDragRegion(SetTitleBarDragRegion);

			QueueInvalidSettingsPrompt();

			// Notify user that drag and drop is disabled
			// Prompt is disabled in the dev environment to prevent issues with the automation testing 
			// ToDo put this in a StartupPromptService
			if
			(
				AppLifecycleHelper.AppEnvironment is not AppEnvironment.Dev &&
				WindowContext.IsRunningAsAdmin &&
				UserSettingsService.ApplicationSettingsService.ShowRunningAsAdminPrompt
			)
			{
				DispatcherQueue.TryEnqueue(async () => await AppRunningAsAdminPromptAsync());
			}
			PerformanceTrace.Mark("mainpage-loaded-end");
		}

		private void Page_Unloaded(object sender, RoutedEventArgs e)
		{
			// The frame can discard this tree (rebuild) while the singleton sources live on
			DetachFromSingletonEvents();
		}

		private void PreviewPane_Loaded(object sender, RoutedEventArgs e)
		{
			if (MainWindow.Instance.Visible)
				_updateDateDisplayTimer.Start();
		}

		private void PreviewPane_Unloaded(object sender, RoutedEventArgs e)
		{
			_updateDateDisplayTimer.Stop();
			FlushPendingPaneSizeWrite();
		}

		private void UpdateDateDisplayTimer_Tick(object sender, object e)
		{
			if (!App.AppModel.IsMainWindowClosed)
				InfoPane?.ViewModel.UpdateDateDisplay();
			else
				App.Logger.LogWarning("UpdateDateDisplayTimer_Tick: Timer firing after window closed!");
		}

		private void AppModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(AppModel.IsMainWindowClosed))
				return;

			// Persist any pane resize still in flight before the dispatcher winds down
			FlushPendingPaneSizeWrite();

			// Ticks dispatched during dispatcher queue shutdown crash in CoreMessaging
			if (App.AppModel.IsMainWindowClosed)
			{
				_updateDateDisplayTimer.Stop();
				_dragRegionSubscription?.Dispose();
				_dragRegionSubscription = null;
			}
			else if (InfoPane is not null && InfoPane.IsLoaded && MainWindow.Instance.Visible)
				_updateDateDisplayTimer.Start();
		}

		private void MainWindow_VisibilityChanged(object sender, WindowVisibilityChangedEventArgs e)
		{
			if (!e.Visible)
				_updateDateDisplayTimer.Stop();
			else if (InfoPane is not null && InfoPane.IsLoaded && !App.AppModel.IsMainWindowClosed)
				_updateDateDisplayTimer.Start();
		}

		private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (InfoPane is null)
				return;

			switch (UserSettingsService.InfoPaneSettingsService.Layout)
			{
				case PreviewPaneLayout.RightSplit:
				case PreviewPaneLayout.RightTabs:
					if (ContentColumn.ActualWidth == ContentColumn.MinWidth)
					{
						QueueVerticalSizePxWrite(e.NewSize.Width - e.PreviousSize.Width);
						UpdatePositioning();
					}

					break;
				case PreviewPaneLayout.Bottom:
					if (ContentRow.ActualHeight == ContentRow.MinHeight)
					{
						QueueHorizontalSizePxWrite(e.NewSize.Height - e.PreviousSize.Height);
						UpdatePositioning();
					}

					break;
				default:
					break;
			}
		}

		// The clamp ranges mirror InfoPaneSettingsService so accumulated values match per-tick writes
		private void QueueVerticalSizePxWrite(double delta)
		{
			_pendingVerticalSizePx = Math.Clamp(EffectiveVerticalSizePx + delta, InfoPaneSettingsService.MinPaneWidthPx, InfoPaneSettingsService.MaxPaneWidthPx);
			RestartPaneSizeWriteDebounce();
		}

		private void QueueHorizontalSizePxWrite(double delta)
		{
			_pendingHorizontalSizePx = Math.Max(InfoPaneSettingsService.MinPaneHeightPx, EffectiveHorizontalSizePx + delta);
			RestartPaneSizeWriteDebounce();
		}

		private void RestartPaneSizeWriteDebounce()
		{
			// Restarting on every tick makes the timer fire once, 300ms after the last one
			_paneSizeWriteDebounceTimer.Stop();
			_paneSizeWriteDebounceTimer.Start();
		}

		private void FlushPendingPaneSizeWrite()
		{
			_paneSizeWriteDebounceTimer.Stop();

			if (_pendingVerticalSizePx is double verticalSizePx)
			{
				_pendingVerticalSizePx = null;
				UserSettingsService.InfoPaneSettingsService.VerticalSizePx = verticalSizePx;
			}

			if (_pendingHorizontalSizePx is double horizontalSizePx)
			{
				_pendingHorizontalSizePx = null;
				UserSettingsService.InfoPaneSettingsService.HorizontalSizePx = horizontalSizePx;
			}
		}

		private void SidebarControl_Loaded(object sender, RoutedEventArgs e)
		{
			PerformanceTrace.Mark("sidebar-loaded-start");
			// Set the correct tab margin on startup
			SidebarAdaptiveViewModel.UpdateTabControlMargin();
			SidebarAdaptiveViewModel.EnsureTabExpansionTrackingInitialized();

			SidebarControl.HoverToOpenDelay = TimeSpan.FromMilliseconds(Constants.DragAndDrop.HoverToOpenTimespan);
			SidebarControl.HoverToExpandDelay = TimeSpan.FromMilliseconds(Constants.DragAndDrop.HoverToExpandTimespan);

			// VM.SidebarDisplayMode rejects Minimal (it only tracks user preference) so the flat tree mirrors SidebarView.DisplayMode separately.
			SidebarAdaptiveViewModel.ActualDisplayMode = SidebarControl.DisplayMode;
			SidebarControl.RegisterPropertyChangedCallback(SidebarView.DisplayModeProperty, (_, _) =>
			{
				if (SidebarControl.DisplayMode is not SidebarDisplayMode.Minimal)
					NavToolbar.MoveSidebarPaneToggleButtonFocusToActivePane();

				SidebarAdaptiveViewModel.ActualDisplayMode = SidebarControl.DisplayMode;
			});
			PerformanceTrace.Mark("sidebar-loaded-end");
		}

		private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => LoadPaneChanged();

		private void UpdatePositioning()
		{
			if (InfoPane is null || !ViewModel.ShouldPreviewPaneBeActive)
			{
				GoToPanePositionState("InfoPanePositionNone");
			}
			else
			{
				var infoPaneSettingsService = UserSettingsService.InfoPaneSettingsService;
				var layout = infoPaneSettingsService.Layout;

				InfoPane.ApplyLayout(layout);

				switch (layout)
				{
					case PreviewPaneLayout.RightSplit:
					case PreviewPaneLayout.RightTabs:
					default:
						InfoPaneSizer.ChangeCursor(SizeWestEastCursor);
						var paneWidth = new GridLength(Math.Max(InfoPaneSettingsService.MinPaneWidthPx, EffectiveVerticalSizePx));
						if (InfoPaneColumnDefinition.Width != paneWidth)
							InfoPaneColumnDefinition.Width = paneWidth;
						GoToPanePositionState("InfoPanePositionRight");
						break;
					case PreviewPaneLayout.Bottom:
						InfoPaneSizer.ChangeCursor(SizeNorthSouthCursor);
						var paneHeight = new GridLength(EffectiveHorizontalSizePx);
						if (InfoPaneRowDefinition.Height != paneHeight)
							InfoPaneRowDefinition.Height = paneHeight;
						GoToPanePositionState("InfoPanePositionBottom");
						break;
				}
			}
		}

		private void GoToPanePositionState(string stateName)
		{
			if (_appliedPanePositionState == stateName)
				return;

			// GoToState returns false when the state group is missing (e.g. moved into a template), so don't cache those as applied
			if (VisualStateManager.GoToState(this, stateName, true))
				_appliedPanePositionState = stateName;
		}

		private void PaneSplitter_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
		{
			if (InfoPane is not null)
			{
				// The completed splitter drag supersedes any window-resize delta still pending
				FlushPendingPaneSizeWrite();

				switch (UserSettingsService.InfoPaneSettingsService.Layout)
				{
					case PreviewPaneLayout.RightSplit or PreviewPaneLayout.RightTabs:
						UserSettingsService.InfoPaneSettingsService.VerticalSizePx = InfoPane.ActualWidth;
						break;
					case PreviewPaneLayout.Bottom:
						UserSettingsService.InfoPaneSettingsService.HorizontalSizePx = InfoPane.ActualHeight;
						break;
				}

				// A drag can end outside the clamped setting, which fires no change event; the next LoadPaneChanged must re-apply
				_appliedPaneLayoutInputs = null;
			}

			this.ChangeCursor(InputSystemCursor.Create(InputSystemCursorShape.Arrow));
		}

		private void ApplySidebarWidthState()
		{
			if (UserSettingsService.AppearanceSettingsService.SidebarWidth > 360)
				VisualStateManager.GoToState(this, "LargeSidebarWidthState", true);
			else if (UserSettingsService.AppearanceSettingsService.SidebarWidth > 280)
				VisualStateManager.GoToState(this, "MediumSidebarWidthState", true);
			else
				VisualStateManager.GoToState(this, "SmallSidebarWidthState", true);
		}

		private void LoadPaneChanged()
		{
			try
			{
				var isHomePage = !(SidebarAdaptiveViewModel.PaneHolder?.ActivePane?.InstanceViewModel?.IsPageTypeNotHome ?? false);
				var isReleaseNotesPage = SidebarAdaptiveViewModel.PaneHolder?.ActivePane?.InstanceViewModel?.IsPageTypeReleaseNotes ?? false;
				var isSettingsPage = SidebarAdaptiveViewModel.PaneHolder?.ActivePane?.InstanceViewModel?.IsPageTypeSettings ?? false;
				var isMultiPane = SidebarAdaptiveViewModel.PaneHolder?.IsMultiPaneActive ?? false;
				var isBigEnough = !App.AppModel.IsMainWindowClosed &&
					(MainWindow.Instance.Bounds.Width > 450 && MainWindow.Instance.Bounds.Height > 450 || RootGrid.ActualWidth > 700 && MainWindow.Instance.Bounds.Height > 360);

				ViewModel.ShouldPreviewPaneBeDisplayed = ((!isHomePage && !isReleaseNotesPage && !isSettingsPage) || isMultiPane) && isBigEnough;
				ViewModel.ShouldPreviewPaneBeActive = UserSettingsService.InfoPaneSettingsService.IsInfoPaneEnabled && ViewModel.ShouldPreviewPaneBeDisplayed;

				// UpdatePositioning is idempotent, so skip it when none of the values it consumes changed.
				// InfoPane realization is included because ApplyLayout must run on a newly loaded pane.
				var paneLayoutInputs = (
					IsInfoPaneRealized: InfoPane is not null,
					Layout: UserSettingsService.InfoPaneSettingsService.Layout,
					VerticalSizePx: EffectiveVerticalSizePx,
					HorizontalSizePx: EffectiveHorizontalSizePx,
					ShouldPreviewPaneBeActive: ViewModel.ShouldPreviewPaneBeActive);
				if (paneLayoutInputs == _appliedPaneLayoutInputs)
					return;

				UpdatePositioning();

				// Cache only after applying so an exception path doesn't skip the retry
				_appliedPaneLayoutInputs = paneLayoutInputs;
			}
			catch (Exception ex)
			{
				// Handle exception in case WinUI Windows is closed
				// (see https://github.com/files-community/Files/issues/15599)

				App.Logger.LogWarning(ex, ex.Message);
			}
		}

		private async void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ViewModel.ShouldPreviewPaneBeActive))
			{
				var infoPaneViewModel = Ioc.Default.GetRequiredService<InfoPaneViewModel>();
				if (ViewModel.ShouldPreviewPaneBeActive)
					await infoPaneViewModel.UpdateSelectedItemPreviewAsync();
				else
					infoPaneViewModel.UnloadPreview();
			}
			else if (e.PropertyName == nameof(ViewModel.SelectedTabItem))
				HandleSidebarTabChange();
		}

		private void HandleSidebarTabChange()
		{
			if (_previousSidebarTab is not null)
				_sidebarScrollByTab[_previousSidebarTab] = SidebarControl.VerticalScrollOffset;

			var newTab = ViewModel.SelectedTabItem;
			_previousSidebarTab = newTab;

			if (newTab is null)
				return;

			var savedOffset = _sidebarScrollByTab.GetValueOrDefault(newTab);
			// Defer to after the flat-tree's tab-state restoration dispatcher work so the content extent has caught up before scrolling.
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => SidebarControl.ScrollToVerticalOffset(savedOffset));
		}

		internal void DetachTabContent(TabBarItem tabItem)
		{
			if (ReferenceEquals(PageContent.Content, tabItem.ContentFrame))
				PageContent.Content = null;

			_sidebarScrollByTab.Remove(tabItem);
			if (ReferenceEquals(_previousSidebarTab, tabItem))
				_previousSidebarTab = null;
		}

		private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
			switch (e.Key)
			{
				case VirtualKey.Menu:
				case VirtualKey.Control:
				case VirtualKey.Shift:
				case VirtualKey.LeftWindows:
				case VirtualKey.RightWindows:
					break;
				default:
					var currentModifiers = HotKeyHelpers.GetCurrentKeyModifiers();
					HotKey hotKey = new((Keys)e.Key, currentModifiers);

					// Prevents the arrow key events from navigating the list instead of switching compact overlay
					if (Commands[hotKey].Code is CommandCodes.EnterCompactOverlay or CommandCodes.ExitCompactOverlay)
						Focus(FocusState.Keyboard);
					break;
			}
		}

		private void NavToolbar_Loaded(object sender, RoutedEventArgs e)
		{
			PerformanceTrace.Mark($"navtoolbar-loaded-{(sender as FrameworkElement)?.Name}");
			UpdateNavToolbarProperties();
		}

		private void PaneSplitter_ManipulationStarted(object sender, ManipulationStartedRoutedEventArgs e)
		{
			this.ChangeCursor(UserSettingsService.InfoPaneSettingsService.Layout is PreviewPaneLayout.Bottom ?
				SizeNorthSouthCursor : SizeWestEastCursor);
		}

		private void SettingsButton_AccessKeyInvoked(UIElement sender, AccessKeyInvokedEventArgs args)
		{
			// Suppress access key invocation if any dialog is open
			if (VisualTreeHelper.GetOpenPopupsForXamlRoot(MainWindow.Instance.Content.XamlRoot).Any())
				args.Handled = true;
		}

		private void Page_PointerReleased(object sender, PointerRoutedEventArgs e)
		{
			// Workaround for issue where clicking an empty area in the window (toolbar, title bar etc) prevents keyboard
			// shortcuts from working properly, see https://github.com/microsoft/microsoft-ui-xaml/issues/6467
			DispatcherQueue.TryEnqueue(() => ContentPageContext.ShellPage?.PaneHolder?.FocusActivePane());
		}

		private void SidebarControl_ItemContextInvoked(object sender, ItemContextInvokedArgs e)
		{
			SidebarAdaptiveViewModel.HandleItemContextInvokedAsync(sender, e);
		}

		private void SidebarControl_ItemDragOver(object sender, ItemDragOverEventArgs e)
		{
			e.DeferUntil(SafetyExtensions.IgnoreExceptions(async () =>
			{
				await SidebarAdaptiveViewModel.HandleItemDragOverAsync(e);
			}, App.Logger));
		}

		private async void SidebarControl_ItemDropped(object sender, ItemDroppedEventArgs e)
		{
			// GetDeferral()/Complete() can throw COMException if the underlying drag operation has already been released (e.g. canceled by the system or window closed)
			var deferral = SafetyExtensions.IgnoreExceptions(() => e.RawEvent.GetDeferral(), App.Logger);

			await SafetyExtensions.IgnoreExceptions(async () =>
			{
				await SidebarAdaptiveViewModel.HandleItemDroppedAsync(e);
			}, App.Logger);

			if (deferral is not null)
				SafetyExtensions.IgnoreExceptions(() => deferral.Complete(), App.Logger);
		}

		private void SidebarControl_ItemInvoked(object sender, ItemInvokedEventArgs e)
		{
			if (sender is not SidebarItem { Item: ISidebarItemModel item })
				return;

			if (item is INavigationControlItem navItem &&
				string.Equals(navItem.Path, "Settings", StringComparison.OrdinalIgnoreCase))
				_ = AnimateSettingsIconAsync();

			SidebarAdaptiveViewModel.HandleItemInvokedAsync(item, e.PointerUpdateKind);
		}

		private async Task AnimateSettingsIconAsync()
		{
			AnimatedIcon.SetState(SettingAnimatedIcon, "Pressed");
			await Task.Delay(140);
			AnimatedIcon.SetState(SettingAnimatedIcon, "Normal");
		}
	}
}
