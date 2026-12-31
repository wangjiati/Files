// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System.IO;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.Win32.Foundation;
using WinRT;
using IO = System.IO;

namespace Files.App
{
	public sealed partial class MainWindow : WindowEx
	{
		private static MainWindow? _Instance;
		public static MainWindow Instance => _Instance ??= new();

		private static (string Path, Task<FilesystemResult<StorageFolder>> Folder)? _preResolvedActivationFolder;

		private bool CanWindowToFront { get; set; } = true;
		private readonly Lock _canWindowToFrontLock = new();
		private bool _isWindowIconInitialized;

		// A frame that never renders must not keep the window hidden.
		private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(3);

		protected override bool PersistPlacement => true;

		public MainWindow() : base(416, 316)
		{
			PerformanceTrace.Mark("mainwindow-ctor-start");
			InitializeComponent();
			PerformanceTrace.Mark("mainwindow-xaml-ready");

			ExtendsContentIntoTitleBar = true;
			PerformanceTrace.Mark("mainwindow-extends-ready");
			Title = "Files";
			AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
			AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
			AppWindow.TitleBar.ButtonPressedBackgroundColor = Colors.Transparent;
			AppWindow.TitleBar.ButtonHoverBackgroundColor = Colors.Transparent;
			PerformanceTrace.Mark("mainwindow-ctor-end");
		}

		private void InitializeWindowIcon()
		{
			if (_isWindowIconInitialized)
				return;

			AppLifecycleHelper.TrySetAppIcon(AppWindow);
			_isWindowIconInitialized = true;
		}

		internal async Task<bool> ActivateWithBackdropAsync()
		{
			var rootFrame = EnsureWindowIsInitialized();
			if (rootFrame is null)
				return false;

			// Submit the initial content and backdrop before the window's normal show animation, but keep it
			// best-effort: environments such as Windows Sandbox or remote sessions may never complete the commit.
			Task commit = Task.CompletedTask;
			try
			{
				PerformanceTrace.Mark("backdrop-commit-request");
				commit = CompositionTarget.GetCompositorForCurrentThread().RequestCommitAsync().AsTask();
			}
			catch (Exception ex)
			{
				Debug.WriteLine(ex);
			}
			PerformanceTrace.Mark("backdrop-commit-requested");

			var firstFrame = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			CompositionTarget.Rendered += OnRendered;
			Closed += OnClosed;
			try
			{
				// Show and activate the window immediately; the compositor presents the requested commit as soon as it is ready.
				Activate();
				PerformanceTrace.Mark("window-activate-called");

				if (!commit.IsCompleted)
					_ = commit.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);

				// Let the initial content paint before starting the remaining initialization, but never wait forever.
				if (await Task.WhenAny(firstFrame.Task, Task.Delay(FirstFrameTimeout)) != firstFrame.Task)
					return true;

				return await firstFrame.Task;
			}
			finally
			{
				CompositionTarget.Rendered -= OnRendered;
				Closed -= OnClosed;
			}

			void OnRendered(object? sender, RenderedEventArgs args)
			{
				if (rootFrame.IsLoaded && firstFrame.TrySetResult(true))
					PerformanceTrace.Mark("composition-rendered");
			}

			void OnClosed(object sender, WindowEventArgs args)
				=> firstFrame.TrySetResult(false);
		}

		public void ShowSplashScreen()
		{
			var rootFrame = EnsureWindowIsInitialized();

			rootFrame?.Navigate(typeof(SplashScreenPage));
		}

		internal void ShowMainPage()
		{
			EnsureWindowIsInitialized()?.Navigate(typeof(MainPage),
				new MainPageNavigationArguments { DeferInitialization = true }, new SuppressNavigationTransitionInfo());
		}

		/// <summary>
		/// Starts resolving the folder that a protocol activation opens, so the lookup runs while the main page lays out.
		/// </summary>
		internal static void PreResolveActivationFolder(object? activatedEventArgs)
		{
			if (activatedEventArgs is not IProtocolActivatedEventArgs eventArgs || !eventArgs.Uri.Query.Contains('='))
				return;

			var parsedArgs = eventArgs.Uri.Query.TrimStart('?').Split('=');
			if (parsedArgs[0] != "folder")
				return;

			var path = Uri.UnescapeDataString(parsedArgs[1].Split('&')[0]);
			_preResolvedActivationFolder = (path, Task.Run(() => FilesystemTasks.Wrap(() => StorageFolder.GetFolderFromPathAsync(path).AsTask())));
		}

		private static Task<FilesystemResult<StorageFolder>> ResolveActivationFolderAsync(string path, (string Path, Task<FilesystemResult<StorageFolder>> Folder)? preResolved)
		{
			if (preResolved is { } folder && folder.Path == path)
				return folder.Folder;

			return FilesystemTasks.Wrap(() => StorageFolder.GetFolderFromPathAsync(path).AsTask());
		}

		[DynamicWindowsRuntimeCast(typeof(OverlappedPresenter))]
		public async Task InitializeApplicationAsync(object? activatedEventArgs)
		{
			// The pre-resolved folder only applies to this activation
			var preResolvedFolder = _preResolvedActivationFolder;
			_preResolvedActivationFolder = null;

			var rootFrame = EnsureWindowIsInitialized();

			if (rootFrame is null)
				return;

			switch (activatedEventArgs)
			{
				case ILaunchActivatedEventArgs launchArgs:
					// Package activation without arguments reports an empty string. Treat it as "no argument"
					// so the app restores the session or opens Home instead of navigating to an empty path,
					// which leaves the window on a never-ending loading state.
					var activationArguments = string.IsNullOrWhiteSpace(launchArgs.Arguments) ? null : launchArgs.Arguments.Trim();
					var launchArguments = activationArguments is not null
						? CommandLineParser.SplitArguments(activationArguments, true)
						: [];
					var newWindowArgumentIndex = Array.IndexOf(launchArguments, AppProcessLauncher.NewWindowArgument);
					if (newWindowArgumentIndex >= 0 && newWindowArgumentIndex + 1 < launchArguments.Length)
					{
						await InitializeFromProtocolAsync(rootFrame, new Uri(launchArguments[newWindowArgumentIndex + 1]));
					}
					else if (activationArguments is not null && launchArguments.Length > 0 &&
						(launchArguments[0].EndsWith($"{AppProcessLauncher.ProtocolScheme}.exe", StringComparison.OrdinalIgnoreCase)
						|| launchArguments[0].EndsWith(AppProcessLauncher.ProtocolScheme, StringComparison.OrdinalIgnoreCase)
						|| launchArguments[0].Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)))
					{
						// WINUI3: When launching from commandline the argument is not ICommandLineActivatedEventArgs (#10370)
						var ppm = CommandLineParser.ParseUntrustedCommands(activationArguments);
						if (ppm.IsEmpty())
						{
							if (!TryStartDeferredMainPage(rootFrame, null))
								rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
						}
						else
							await InitializeFromCmdLineArgsAsync(rootFrame, ppm, Program.ConsumeLaunchCwd());
					}
					else if (rootFrame.Content is MainPage { IsDeferredInitializationPending: true } deferredMainPage)
					{
						// The page shown before first paint starts its tabs in place instead of being rebuilt.
						deferredMainPage.StartDeferredInitialization(activationArguments);
					}
					else if (rootFrame.Content is null || rootFrame.Content is SplashScreenPage || !MainPageViewModel.AppInstances.Any())
					{
						// When the navigation stack isn't restored navigate to the first page,
						// configuring the new page by passing required information as a navigation parameter
						rootFrame.Navigate(typeof(MainPage), activationArguments, new SuppressNavigationTransitionInfo());
					}
					else if (!(string.IsNullOrEmpty(activationArguments) && MainPageViewModel.AppInstances.Count > 0))
					{
						// Bring to foreground (#14730)
						Win32Helper.BringToForegroundEx(new(WindowHandle));

						await NavigationHelpers.AddNewTabByPathAsync(typeof(ShellPanesPage), activationArguments!, true);
					}
					else
					{
						rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					}
					break;

				case IProtocolActivatedEventArgs eventArgs:
					await InitializeFromProtocolAsync(rootFrame, eventArgs.Uri, preResolvedFolder);
					break;

				case ICommandLineActivatedEventArgs cmdLineArgs:
					var operation = cmdLineArgs.Operation;
					var cmdLineString = operation.Arguments;
					var activationPath = operation.CurrentDirectoryPath;

					var parsedCommands = CommandLineParser.ParseUntrustedCommands(cmdLineString);
					if (parsedCommands is not null && parsedCommands.Count > 0)
					{
						await InitializeFromCmdLineArgsAsync(rootFrame, parsedCommands, activationPath);
					}
					else if (!TryStartDeferredMainPage(rootFrame, null))
					{
						rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					}
					break;

				case IFileActivatedEventArgs fileArgs:
					try
					{
						if (fileArgs.Files is null || fileArgs.Files.Count == 0)
						{
							break;
						}

						var index = 0;
						if (TryStartDeferredMainPage(rootFrame, fileArgs.Files.First().Path))
						{
							index = 1;
						}
						else if (rootFrame.Content is null || rootFrame.Content is SplashScreenPage || !MainPageViewModel.AppInstances.Any())
						{
							// When the navigation stack isn't restored navigate to the first page,
							// configuring the new page by passing required information as a navigation parameter
							rootFrame.Navigate(typeof(MainPage), fileArgs.Files.First().Path, new SuppressNavigationTransitionInfo());
							index = 1;
						}
						else
						{
							// Bring to foreground (#14730)
							Win32Helper.BringToForegroundEx(new(WindowHandle));
						}

						for (; index < fileArgs.Files.Count; index++)
						{
							await NavigationHelpers.AddNewTabByPathAsync(typeof(ShellPanesPage), fileArgs.Files[index].Path, true);
						}
					}
					catch (Exception ex)
					{
						App.Logger.LogWarning(ex, "Failed to open files.");
						if (!TryStartDeferredMainPage(rootFrame, null) &&
							(rootFrame.Content is null || rootFrame.Content is SplashScreenPage || !MainPageViewModel.AppInstances.Any()))
							rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
						else
							Win32Helper.BringToForegroundEx(new(WindowHandle));
					}
					break;

				case IStartupTaskActivatedEventArgs startupArgs:
					// Just launch the app with no arguments
					if (!TryStartDeferredMainPage(rootFrame, null))
						rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					break;

				default:
					// Just launch the app with no arguments
					if (!TryStartDeferredMainPage(rootFrame, null))
						rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					break;
			}

			var appWindow = AppWindow;
			if (appWindow is not null && !appWindow.IsVisible)
			{
				appWindow.Show();
				Activate();

				// Bring to foreground (#14730) in case Activate() doesn't
				Win32Helper.BringToForegroundEx(new(WindowHandle));
			}

			if (Windows.Win32.PInvoke.IsIconic(new(WindowHandle)) && appWindow?.Presenter is OverlappedPresenter overlapped)
				overlapped.Restore();
		}

		private static bool TryStartDeferredMainPage(Frame rootFrame, object? parameter)
		{
			if (rootFrame.Content is not MainPage { IsDeferredInitializationPending: true } deferredMainPage)
				return false;

			deferredMainPage.StartDeferredInitialization(parameter);
			return true;
		}

		private async Task InitializeFromProtocolAsync(
			Frame rootFrame,
			Uri uri,
			(string Path, Task<FilesystemResult<StorageFolder>> Folder)? preResolvedFolder = null)
		{
			if (uri.AbsoluteUri == $"{AppProcessLauncher.ProtocolScheme}:" || !uri.Query.Contains('='))
			{
				rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
				Win32Helper.BringToForegroundEx(new(WindowHandle));
				_ = EnsureContentHasKeyboardFocusAsync();
				return;
			}

			var parsedArgs = uri.Query.TrimStart('?').Split('=');
			var unescapedValue = Uri.UnescapeDataString(parsedArgs[1].Split('&')[0]);
			if (parsedArgs[0] == "tab" && parsedArgs.Length > 3 &&
				int.TryParse(parsedArgs[2].Split('&')[0], out var dx) &&
				int.TryParse(parsedArgs[3], out var dy))
				AppWindow?.Move(new(dx - 100, dy - 16));

			switch (parsedArgs[0])
			{
				case "tab":
					rootFrame.Navigate(typeof(MainPage),
						new MainPageNavigationArguments() { Parameter = TabBarItemParameter.Deserialize(unescapedValue), IgnoreStartupSettings = true },
						new SuppressNavigationTransitionInfo());
					break;
				case "folder":
					unescapedValue = await NormalizeFolderPathAsync(unescapedValue, preResolvedFolder);
					rootFrame.Navigate(typeof(MainPage),
						new MainPageNavigationArguments() { Parameter = unescapedValue, IgnoreStartupSettings = true },
						new SuppressNavigationTransitionInfo());
					break;
				case "cmd":
					var ppm = CommandLineParser.ParseUntrustedCommands(unescapedValue);
					if (ppm.IsEmpty())
						rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					else
						await InitializeFromCmdLineArgsAsync(rootFrame, ppm, Environment.CurrentDirectory);
					break;
				default:
					rootFrame.Navigate(typeof(MainPage), null, new SuppressNavigationTransitionInfo());
					break;
			}
		}

		private async Task EnsureContentHasKeyboardFocusAsync()
		{
			await Task.Delay(100);
			Ioc.Default.GetService<IContentPageContext>()?.ShellPage?.PaneHolder?.FocusActivePane();
		}

		// Short (8.3) names need a shell lookup to normalize (#6190); regular full paths already are their long form.
		private static async Task<string> NormalizeFolderPathAsync(
			string path,
			(string Path, Task<FilesystemResult<StorageFolder>> Folder)? preResolvedFolder = null)
		{
			if (string.IsNullOrWhiteSpace(path) || (preResolvedFolder is null && !path.Contains('~')))
				return path;

			var folderResult = await ResolveActivationFolderAsync(path, preResolvedFolder);
			if (folderResult.Result is { } folder && !string.IsNullOrEmpty(folder.Path))
				return folder.Path;

			return path;
		}

		[DynamicWindowsRuntimeCast(typeof(Frame))]
		private Frame? EnsureWindowIsInitialized()
		{
			try
			{
				// NOTE:
				//  Do not repeat app initialization when the Window already has content,
				//  just ensure that the window is active
				if (Instance.Content is not Frame rootFrame)
				{
					PerformanceTrace.Mark("window-ensure-start");
					// Create a Frame to act as the navigation context and navigate to the first page
					rootFrame = new() { CacheSize = 1 };
					rootFrame.Loaded += (_, _) =>
					{
						if (!_isWindowIconInitialized)
							rootFrame.RunAfterNextRender(InitializeWindowIcon);
					};
					rootFrame.NavigationFailed += (s, e) =>
					{
						throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
					};

					// Place the frame in the current Window
					Instance.Content = rootFrame;
					PerformanceTrace.Mark("window-content-set");
					Ioc.Default.GetRequiredService<IAppThemeModeService>().SetAppThemeMode(this, callThemeModeChangedEvent: false);
					PerformanceTrace.Mark("window-theme-set");
					Ioc.Default.GetRequiredService<IResourcesService>().LoadAppResources(Ioc.Default.GetRequiredService<IAppearanceSettingsService>());
					PerformanceTrace.Mark("window-resources-loaded");
				}

				if (SystemBackdrop is null)
				{
					// Initialize the active material directly instead of transitioning from its inactive fallback.
					var backdrop = new AppSystemBackdrop();
					backdrop.SetInputActive(true);
					SystemBackdrop = backdrop;
					PerformanceTrace.Mark("window-backdrop-set");
				}

				return rootFrame;
			}
			catch (COMException)
			{
				return null;
			}
		}

		private async Task InitializeFromCmdLineArgsAsync(Frame rootFrame, ParsedCommands parsedCommands, string activationPath = "")
		{
			async Task PerformNavigationAsync(string? payload, string? selectItem = null)
			{
				if (!string.IsNullOrEmpty(payload))
				{
					payload = ShellHelpers.ResolveShellPath(payload);
					payload = await NormalizeFolderPathAsync(payload);
				}

				var generalSettingsService = Ioc.Default.GetService<IGeneralSettingsService>();

				double boundsWidth = 0;
				try
				{
					boundsWidth = Bounds.Width;
				}
				catch (Exception ex)
				{
					// Handle exception in case WinUI Windows is closed
					// (see https://github.com/files-community/Files/issues/15599)

					App.Logger.LogWarning(ex, ex.Message);
					return;
				}

				var paneNavigationArgs = new PaneNavigationArguments
				{
					LeftPaneNavPathParam = payload,
					LeftPaneSelectItemParam = selectItem,
					RightPaneNavPathParam = boundsWidth > Constants.UI.MultiplePaneWidthThreshold && (generalSettingsService?.AlwaysOpenDualPaneInNewTab ?? false) ? "Home" : null,
				};

				if (TryStartDeferredMainPage(rootFrame, paneNavigationArgs))
				{
					// The deferred page consumes the initial navigation parameter itself
				}
				else if (rootFrame.Content is MainPage && MainPageViewModel.AppInstances.Any())
				{
					// Bring to foreground (#14730)
					Win32Helper.BringToForegroundEx(new(WindowHandle));

					var existingTabIndex = MainPageViewModel.AppInstances
						.Select((tabItem, idx) => new { tabItem, idx })
						.FirstOrDefault(x =>
							x.tabItem.NavigationParameter!.NavigationParameter is PaneNavigationArguments paneArgs &&
							(paneNavigationArgs.LeftPaneNavPathParam == paneArgs.LeftPaneNavPathParam ||
							paneNavigationArgs.LeftPaneNavPathParam == paneArgs.RightPaneNavPathParam))?.idx ?? -1;

					if (existingTabIndex >= 0)
						App.AppModel.TabStripSelectedIndex = existingTabIndex;
					else
						await NavigationHelpers.AddNewTabByParamAsync(typeof(ShellPanesPage), paneNavigationArgs);
				}
				else
					rootFrame.Navigate(typeof(MainPage), paneNavigationArgs, new SuppressNavigationTransitionInfo());
			}
			foreach (var command in parsedCommands)
			{
				switch (command.Type)
				{
					case ParsedCommandType.OpenDirectory:
					case ParsedCommandType.OpenPath:
					case ParsedCommandType.ExplorerShellCommand:
						var selectItemCommand = parsedCommands.FirstOrDefault(x => x.Type == ParsedCommandType.SelectItem);
						await PerformNavigationAsync(command.Payload, selectItemCommand?.Payload);
						break;

					case ParsedCommandType.SelectItem:
						if (IO.Path.IsPathRooted(command.Payload))
							await PerformNavigationAsync(IO.Path.GetDirectoryName(command.Payload), IO.Path.GetFileName(command.Payload));
						break;

					case ParsedCommandType.TagFiles:
						var tagService = Ioc.Default.GetRequiredService<IFileTagsSettingsService>();
						var tag = tagService.GetTagsByName(command.Payload).FirstOrDefault();
						foreach (var file in command.Args.Skip(1))
						{
							var fileFRN = await FilesystemTasks.Wrap(() => StorageHelpers.ToStorageItem<IStorageItem>(file))
								.OnSuccess(item => FileTagsHelper.GetFileFRN(item));
							if (fileFRN is not null)
							{
								var tagUid = tag is not null ? new[] { tag.Uid } : [];
								var dbInstance = FileTagsHelper.GetDbInstance();
								dbInstance.SetTags(file, fileFRN, tagUid);
								await FileTagsHelper.WriteFileTagAsync(file, tagUid);
							}
						}
						break;

					case ParsedCommandType.Unknown:
						if (command.Payload.Equals("."))
						{
							await PerformNavigationAsync(activationPath);
						}
						else
						{
							if (!string.IsNullOrEmpty(command.Payload))
							{
								var target = IO.Path.GetFullPath(IO.Path.Combine(activationPath, command.Payload));
								await PerformNavigationAsync(target);
							}
							else
							{
								await PerformNavigationAsync(null);
							}
						}
						break;

					case ParsedCommandType.OutputPath:
						App.OutputPath = command.Payload;
						break;
				}
			}
		}

		public bool SetCanWindowToFront(bool canWindowToFront)
		{
			lock (_canWindowToFrontLock)
			{
				if (CanWindowToFront != canWindowToFront)
				{
					CanWindowToFront = canWindowToFront;
					return true;
				}
				return false;
			}
		}

		protected override bool OnWindowMessageReceived(uint message, WPARAM wParam, LPARAM lParam, ref LRESULT result)
		{
			if ((!CanWindowToFront) && message == Windows.Win32.PInvoke.WM_WINDOWPOSCHANGING)
			{
				Win32Helper.ForceWindowPosition(lParam.Value);
				return true;
			}
			else if (message == Windows.Win32.PInvoke.WM_MENUCHAR && (wParam.Value & 0xFFFF) == '\r')
			{
				result = new(Win32PInvoke.MNC_CLOSE << 16);
				return true;
			}

			return false;
		}
	}
}
