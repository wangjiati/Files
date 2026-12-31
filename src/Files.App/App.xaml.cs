// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Helpers.Application;
using Files.App.Utils.Serialization.Implementation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Win32;
using WinRT;

namespace Files.App
{
	/// <summary>
	/// Represents the entry point of UI for Files app.
	/// </summary>
	public partial class App : Application
	{
		public static TaskCompletionSource? SplashScreenLoadingTCS { get; private set; }
		public static string? OutputPath { get; set; }

		private static FlyoutBase? _LastOpenedFlyout;
		private static bool _isWindowTeardownCompleted;
		private static bool _isWindowClosing;

		private static readonly TaskCompletionSource _launchCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
#if !DISTRIBUTION_MSIX
		internal static event EventHandler<string>? ServerChanged;
		internal static bool CanRestorePreviousSession => true;

		internal static void NotifyServerChanged(string name) => UiDispatcher?.TryEnqueue(() =>
		{
			if (ServerChanged is not { } handlers)
				return;
			foreach (EventHandler<string> handler in handlers.GetInvocationList())
				SafetyExtensions.IgnoreExceptions(() => handler(null, name), Logger);
		});
#endif
		public static FlyoutBase? LastOpenedFlyout
		{
			set
			{
				_LastOpenedFlyout = value;

				if (_LastOpenedFlyout is not null)
					_LastOpenedFlyout.Closed += LastOpenedFlyout_Closed;
			}
		}

		// TODO: Replace with DI
		public static QuickAccessManager QuickAccessManager { get; private set; } = null!;
		public static StorageHistoryWrapper HistoryWrapper { get; private set; } = null!;
		public static FileTagsManager FileTagsManager { get; private set; } = null!;
		public static LibraryManager LibraryManager { get; private set; } = null!;
		public static AppModel AppModel { get; private set; } = null!;
		public static ILogger Logger { get; private set; } = NullLogger.Instance;

		public static Microsoft.UI.Dispatching.DispatcherQueue? UiDispatcher { get; private set; }

		private static int deferredServerWarmupRequested;
		private static readonly TaskCompletionSource<bool> serverWarmupTrigger = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private static readonly TaskCompletionSource<bool> initialFolderLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

		// The server startup warmups are CPU/shell heavy; run them after the first folder is visible
		// instead of competing with window creation and the first listing.
		private static void QueueDeferredServerWarmup(IAppServerService appServer)
		{
			if (Interlocked.Exchange(ref deferredServerWarmupRequested, 1) != 0)
				return;

			_ = Task.Run(async () =>
			{
				await Task.WhenAny(serverWarmupTrigger.Task, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false);
				await Task.Delay(TimeSpan.FromMilliseconds(300)).ConfigureAwait(false);
				PerformanceTrace.Mark("server-warmup-start");
				await SafetyExtensions.IgnoreExceptions(appServer.InitializeAsync, Logger).ConfigureAwait(false);
				PerformanceTrace.Mark("server-warmup-done");
			});
		}

		internal static void NotifyInitialFolderLoaded()
		{
			initialFolderLoaded.TrySetResult(true);
			if (Volatile.Read(ref deferredServerWarmupRequested) == 1)
				serverWarmupTrigger.TrySetResult(true);
		}

		internal static bool HasInitialFolderLoaded => serverWarmupTrigger.Task.IsCompleted;

		internal static bool HasLoadedInitialFolder => initialFolderLoaded.Task.IsCompleted;

		internal static Task WaitForInitialFolderLoadedAsync() => initialFolderLoaded.Task;

		internal static async Task WaitForStartupBackgroundAsync()
		{
			await Task.WhenAny(serverWarmupTrigger.Task, Task.Delay(TimeSpan.FromSeconds(3)));
			await Task.Delay(TimeSpan.FromMilliseconds(300));
		}

		/// <summary>
		/// Initializes an instance of <see cref="App"/>.
		/// </summary>
		public App()
		{
			PerformanceTrace.Mark("app-ctor-start");
			InitializeComponent();
			PerformanceTrace.Mark("app-xaml-ready");

			// Configure exception handlers
			AppLifecycleHelper.RecordFirstChanceExceptions();
			UnhandledException += (sender, e) => AppLifecycleHelper.HandleAppUnhandledException(e.Exception, true, "Application.UnhandledException", e.Message);
			AppDomain.CurrentDomain.UnhandledException += (sender, e) => AppLifecycleHelper.HandleAppUnhandledException(e.ExceptionObject as Exception, false, "AppDomain.UnhandledException");
			TaskScheduler.UnobservedTaskException += (sender, e) => AppLifecycleHelper.HandleAppUnhandledException(e.Exception, false, "TaskScheduler.UnobservedTaskException");
			AppDomain.CurrentDomain.ProcessExit += static (_, _) =>
			{
				// Every terminal path (graceful close, Environment.Exit after an unhandled
				// exception) funnels here: persist debounced settings writes before anything else.
				SafetyExtensions.IgnoreExceptions(() => SettingsFlushDebouncer.FlushAll(TimeSpan.FromSeconds(3)));
				SafetyExtensions.IgnoreExceptions(() => Ioc.Default.GetService<FileLoggerProvider>()?.TryCompleteAndFlush(TimeSpan.FromSeconds(2)));
			};
			PerformanceTrace.Mark("app-ctor-end");
		}

		/// <summary>
		/// Gets invoked when the application is launched normally by the end user.
		/// </summary>
		protected override void OnLaunched(LaunchActivatedEventArgs e)
		{
			PerformanceTrace.Mark("onlaunched-start");
			UiDispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
#if DISTRIBUTION_MSIX
			// A session that cannot be opened must not leave a fault behind on a task nobody watches
			_ = SafetyExtensions.IgnoreExceptions(async () => await ServerSession, App.Logger);
#endif

			// Constructed on the UI thread: the ctor subscribes the UI-thread-only Clipboard.ContentChanged
			AppModel = new AppModel();

			_ = SafetyExtensions.WrapAsync(ActivateAsync, (_, ex) =>
			{
				// A failed launch must not leave a pending activation waiting forever
				_launchCompleted.TrySetResult();

				// Startup failures used to be swallowed here: the window stayed invisible with no trace.
				var details = ex?.ToString() ?? "Unknown startup failure.";
				Debug.WriteLine(details);
				try
				{
					SystemIO.File.WriteAllText(SystemIO.Path.Combine(SystemIO.Path.GetTempPath(), "files-startup-error.txt"), details);
				}
				catch (Exception writeException)
				{
					Debug.WriteLine(writeException);
				}

				AppLifecycleHelper.HandleAppUnhandledException(ex, true, "App.OnLaunched.ActivateAsync");
				return Task.CompletedTask;
			});

			async Task ActivateAsync()
			{
				PerformanceTrace.Mark("activate-start");
				var startup = Stopwatch.StartNew();
				var appActivationArguments = Program.LaunchActivationArguments
					?? Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
				var isStartupTask = appActivationArguments.Data is Windows.ApplicationModel.Activation.IStartupTaskActivatedEventArgs;

				// The folder a protocol launch opens is resolved while the window and main page initialize
				MainWindow.PreResolveActivationFolder(appActivationArguments.Data);

				// Build the DI container and initialize the Shell image list off-thread while the window initializes
				var appModel = AppModel;
				var servicesTask = Task.Run(() =>
				{
					var provider = AppLifecycleHelper.ConfigureHost(appModel);

					// Configure Ioc here so Ioc.Default-dependent constructions warm off-thread too.
					Ioc.Default.ConfigureServices(provider);
					Logger = provider.GetRequiredService<ILogger<App>>();
					PerformanceTrace.Attach(Logger);

					try
					{
						_ = provider.GetRequiredService<IFileTagsSettingsService>();

						// Load the appearance settings needed for the first frame off the UI thread.
						if (isStartupTask && provider.GetRequiredService<IGeneralSettingsService>().CloseToBackground)
							return provider;
						var appearanceSettings = provider.GetRequiredService<IAppearanceSettingsService>();
						_ = appearanceSettings.AppThemeMode;
						_ = appearanceSettings.AppThemeBackdropMaterial;
					}
					catch (Exception ex)
					{
						// Retry UI-thread-only constructors using the same provider on first use.
						Logger.LogWarning(ex, "Could not warm up settings in the background.");
					}
					return provider;
				});

				// WinRT thumbnails can initialize the same Shell cache outside our icon helpers.
				_ = STATask.RunPooled(WindowsStorableHelpers.InitializeShellImageList, Logger);

				// Native AOT opens the main page directly; JIT builds show the lightweight splash page for the first frame.
				var showSplashScreen = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;

				if (!isStartupTask)
				{
					// Construct the window while appearance settings are loaded.
					PerformanceTrace.Mark("mainwindow-create-start");
					_ = MainWindow.Instance;
					PerformanceTrace.Mark("mainwindow-create-end");
				}

				var serviceProvider = await servicesTask;
				PerformanceTrace.Mark("services-ready");

				var userSettingsService = Ioc.Default.GetRequiredService<IUserSettingsService>();
				PerformanceTrace.Mark("settings-resolved");
				var appServer = serviceProvider.GetRequiredService<IAppServerService>();
				PerformanceTrace.Mark("server-resolved");
				if (isStartupTask && userSettingsService.GeneralSettingsService.CloseToBackground)
				{
					var serverInitialization = Task.Run(async () => await SafetyExtensions.IgnoreExceptions(appServer.InitializeAsync, Logger));
					await serverInitialization;
					await SafetyExtensions.IgnoreExceptions(async () => await appServer.DisposeAsync(), Logger);
					_launchCompleted.TrySetResult();
					Exit();
					return;
				}

				if (isStartupTask)
					Program.RegisterCurrentInstance();

				QueueDeferredServerWarmup(appServer);
				PerformanceTrace.Mark("server-init-queued");

				PerformanceTrace.Mark("managers-start");
				// TODO: Replace with DI
				QuickAccessManager = Ioc.Default.GetRequiredService<QuickAccessManager>();
				HistoryWrapper = Ioc.Default.GetRequiredService<StorageHistoryWrapper>();
				FileTagsManager = Ioc.Default.GetRequiredService<FileTagsManager>();
				LibraryManager = Ioc.Default.GetRequiredService<LibraryManager>();
				AppModel = Ioc.Default.GetRequiredService<AppModel>();
				PerformanceTrace.Mark("managers-ready");

				MainWindow.Instance.Closed += Window_Closed;
				MainWindow.Instance.Activated += Window_Activated;

				// The launch builds the first tab; a second activation waits until it exists
				Task? firstTabTask = null;

				if (showSplashScreen)
				{
					MainWindow.Instance.ShowSplashScreen();
				}
				else
				{
					MainWindow.Instance.ShowMainPage();

					// The main page is already the window content, so the first tab can be built
					// before the window is presented: the first frame then shows the folder pane
					// and the listing starts while the compositor commits that frame.
					firstTabTask = SafetyExtensions.IgnoreExceptions(() => MainWindow.Instance.InitializeApplicationAsync(appActivationArguments.Data), Logger);
				}

				PerformanceTrace.Mark("page-shown");
				// Warm shell file-type names while the compositor commits the initial frame.
				_ = Task.Run(Files.App.Utils.Storage.FileTypesHelper.Prewarm);
				if (!await MainWindow.Instance.ActivateWithBackdropAsync())
				{
					_launchCompleted.TrySetResult();
					return;
				}

				PerformanceTrace.Mark("first-frame");
				Logger.LogInformation("Startup: initial content rendered after {Elapsed} ms", startup.ElapsedMilliseconds);
				_ = serviceProvider.GetRequiredService<ICommandManager>();

				var telemetryInitialization = AppLifecycleHelper.AppEnvironment is AppEnvironment.Dev
					? Task.CompletedTask
					: Task.Run(AppLifecycleHelper.ConfigureSentry);


				Logger.LogInformation($"App launched. Launch args type: {appActivationArguments.Data.GetType().Name}");

				_ = SafetyExtensions.IgnoreExceptions(() => appServer.SetWindowHandleAsync(MainWindow.Instance.WindowHandle), Logger);
				if (showSplashScreen)
					firstTabTask = MainWindow.Instance.InitializeApplicationAsync(appActivationArguments.Data);

				// A second activation waits until the window and the first tab exist (#19333)
				if (firstTabTask is not null)
					await firstTabTask;
				_launchCompleted.TrySetResult();

				await telemetryInitialization;
				if (!isStartupTask)
					await WaitForStartupBackgroundAsync();
				await AppLifecycleHelper.InitializeAppComponentsAsync();
			}
		}

		/// <summary>
		/// Gets invoked when the application is activated.
		/// </summary>
		public async Task OnActivatedAsync(AppActivationArguments activatedEventArgs)
		{
			var activatedEventArgsData = activatedEventArgs.Data;

			Logger.LogInformation($"The app is being activated. Activation type: {activatedEventArgsData?.GetType().Name ?? "Unknown"}");

			// An activation can arrive before the launch created the window (#19333)
			await _launchCompleted.Task;

			// InitializeApplication accesses UI, needs to be called on UI thread
			await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(()
				=> MainWindow.Instance.InitializeApplicationAsync(activatedEventArgsData));
		}

		/// <summary>
		/// Gets invoked when the main window is activated.
		/// </summary>
		private void Window_Activated(object sender, WindowActivatedEventArgs args)
		{
			Logger.LogInformation($"Window_Activated: State={args.WindowActivationState}");

			ActiveSessionTracker.OnActivationChanged(args.WindowActivationState != WindowActivationState.Deactivated);

			if (!_isWindowClosing && args.WindowActivationState != WindowActivationState.Deactivated)
				AppModel.IsMainWindowClosed = false;
		}

		/// <summary>
		/// Gets invoked when the application execution is closed.
		/// </summary>
		/// <remarks>
		/// Saves the current state of the app such as opened tabs, and disposes all cached resources.
		/// </remarks>
		private async void Window_Closed(object sender, WindowEventArgs args)
		{
			if (_isWindowTeardownCompleted)
				return;

			args.Handled = true;
			if (_isWindowClosing)
				return;

			if (_LastOpenedFlyout?.IsOpen ?? false)
			{
				_LastOpenedFlyout.Closed += (_, _) => MainWindow.Instance.Close();
				_LastOpenedFlyout.Hide();
				return;
			}

			_isWindowClosing = true;

			// The selection has to be read before the teardown below removes the pages
			var fileDialogSelection = CaptureFileDialogSelection();

			// Outgoing COM calls fail while a close sent from another thread is being dispatched
			if (PInvoke.InSendMessage())
				await Task.Yield();

			AppModel.IsMainWindowClosed = true;

			// Continuations posted from here on run during XAML teardown; WASDK 2.6.5 lets an
			// exception escaping such a handler fail-fast the process (ui-xaml#10447 family),
			// skipping the finally/ProcessExit settings flush. Guard them until process exit.
			if (SynchronizationContext.Current is { } syncContext)
			{
				SynchronizationContext.SetSynchronizationContext(new TeardownSafeSynchronizationContext(syncContext));
				Logger.LogInformation($"Teardown sync context guard installed over {syncContext.GetType().Name}.");
			}
			else
			{
				Logger.LogWarning("Teardown sync context guard skipped: no current context.");
			}

			_ = SafetyExtensions.IgnoreExceptions(() => Ioc.Default.GetRequiredService<IAppServerService>().SetWindowHandleAsync(0), Logger);
			Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().UnregisterKey();
			ActiveSessionTracker.OnActivationChanged(false);

			try
			{
				FilePropertiesHelpers.DestroyCachedWindows();
				MainWindow.Instance.CloseOtherWindows();

				var settings = Ioc.Default.GetRequiredService<IUserSettingsService>();
				var commands = Ioc.Default.GetRequiredService<ICommandManager>();
				if (settings.GeneralSettingsService.ContinueLastSessionOnStartUp || settings.AppSettingsService.RestoreTabsOnStartup)
					AppLifecycleHelper.SaveSessionTabs();
				else
					await commands.CloseAllTabs.ExecuteAsync();

				// Later teardown awaits pump messages while a close-window fail-fast (S3) can
				// still crash the process; persist the session writes before those pump windows.
				SafetyExtensions.IgnoreExceptions(() => SettingsFlushDebouncer.FlushAll(TimeSpan.FromSeconds(3)), Logger);

				MainWindow.Instance.AppWindow.Hide();
				SafetyExtensions.IgnoreExceptions(() => Ioc.Default.GetRequiredService<InfoPaneViewModel>().UnloadPreview());

				if (settings.GeneralSettingsService.CloseToBackground && settings.AppSettingsService.ShowBackgroundRunningNotification)
				{
					SafetyExtensions.IgnoreExceptions(() =>
					{
						AppToastNotificationHelper.ShowBackgroundRunningToast();
						settings.AppSettingsService.ShowBackgroundRunningNotification = false;
					});
				}

				SafetyExtensions.IgnoreExceptions(() =>
				{
					var dataPackage = Clipboard.GetContent();
					var isOwnedFileClipboard = AppRuntime.Current.PackageFamilyName is { } packageFamilyName
						? dataPackage.Properties.PackageFamilyName == packageFamilyName
						: ClipboardFileOperations.WasFileClipboardSetByThisProcess;
					if (isOwnedFileClipboard && dataPackage.Contains(StandardDataFormats.StorageItems))
						Clipboard.Flush();
				}, Logger);

				await Task.Run(FileOperationsHelpers.WaitForCompletion);
			}
			catch (Exception ex)
			{
				Logger.LogWarning(ex, "Failed to finish window teardown.");
			}
			finally
			{
				// A file dialog caller stays blocked until this is signalled, so it runs on every teardown path
				CompleteFileDialogRequest(fileDialogSelection);

				// Persist debounced settings writes (e.g. session tabs) before the server
				// session is torn down; ProcessExit covers the remaining exit paths.
				SafetyExtensions.IgnoreExceptions(() => SettingsFlushDebouncer.FlushAll(TimeSpan.FromSeconds(3)), Logger);
				await SafetyExtensions.IgnoreExceptions(async () => await Ioc.Default.GetRequiredService<IAppServerService>().DisposeAsync(), Logger);
				_isWindowTeardownCompleted = true;
				MainWindow.Instance.Close();
			}
		}

		private static string[] CaptureFileDialogSelection()
		{
			if (OutputPath is null)
				return [];

			var instance = MainPageViewModel.AppInstances.FirstOrDefault(tab => tab.TabItemContent?.IsCurrentInstance == true);
			var items = (instance?.TabItemContent as ShellPanesPage)?.ActivePane?.SlimContentPage?.SelectedItems;

			return items?.Select(item => item.ItemPath).OfType<string>().ToArray() ?? [];
		}

		private void CompleteFileDialogRequest(string[] selection)
		{
			if (OutputPath is null)
				return;

			try
			{
				System.IO.File.WriteAllLines(OutputPath, selection);

				using var eventHandle = PInvoke.CreateEvent(null, false, false, "FILEDIALOG");
				if (!PInvoke.SetEvent(eventHandle))
					Logger.LogWarning("Failed to signal the file dialog completion event.");
			}
			catch (Exception ex)
			{
				Logger.LogWarning(ex, "Failed to complete the file dialog request.");
			}
		}

		/// <summary>
		/// Gets invoked when the last opened flyout is closed.
		/// </summary>
		[DynamicWindowsRuntimeCast(typeof(FlyoutBase))]
		private static void LastOpenedFlyout_Closed(object? sender, object e)
		{
			if (sender is not FlyoutBase flyoutBase)
				return;

			flyoutBase.Closed -= LastOpenedFlyout_Closed;
			if (_LastOpenedFlyout == flyoutBase)
				_LastOpenedFlyout = null;
		}
	}
}
