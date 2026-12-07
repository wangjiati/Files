// Copyright (c) Files Community
// Licensed under the MIT License.

#if DISTRIBUTION_MSIX
using Files.App.Server.Core;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;

namespace Files.App.Services;

internal sealed class PackagedAppServerService : IAppServerService
{
	private readonly Task<Server.AppService> serverSession;

	// Must be public: the DI container only considers public constructors.
	public PackagedAppServerService()
	{
		serverSession = App.ServerSession;
	}

	// A synchronous call into the server, which the sidebar reads while the server may be starting or
	// gone: a fault here reaches the caller from a UI callback and takes the window down
	public int CloudProviderGroupCount
	{
		get
		{
			try
			{
				return Server.DriveService.CloudProviderGroupCount;
			}
			catch (Exception ex) when (ex is COMException or InvalidOperationException)
			{
				Helpers.CrashBreadcrumbs.Mark($"the cloud provider count failed: 0x{ex.HResult:X8}");
				App.Logger.LogInformation("The cloud provider count could not be read.{NewLine}{Error}", Environment.NewLine, ex);
				return 0;
			}
		}
	}

	public async Task InitializeAsync()
	{
		try
		{
			await serverSession;
			await Server.AppService.InitializeAsync();
		}
		catch (Exception ex)
		{
			// The app starts without the services of the server until it answers again
			Helpers.CrashBreadcrumbs.Mark($"the server could not be initialized: 0x{ex.HResult:X8}");
			App.Logger.LogError("The server could not be initialized.{NewLine}{Error}", Environment.NewLine, ex);
		}
	}

	public Task SetWindowHandleAsync(long handle) => App.SetServerWindowHandleAsync(handle);

	public async Task<IReadOnlyList<ShellNewEntry>> GetShellNewEntriesAsync() =>
		(await Server.ShellService.GetShellNewEntriesAsync()).Select(ToEntry).ToArray();

	public async Task<ShellNewEntry?> GetShellNewEntryAsync(string extension)
	{
		var entry = await Server.ShellService.GetShellNewEntryAsync(extension);
		return entry is null ? null : ToEntry(entry);
	}

	public async Task<IReadOnlyList<string>> GetWslDistributionsAsync() =>
		(await Server.DriveService.GetWslDistributionsAsync()).ToArray();

	public async Task<IReadOnlyList<ShellLibraryItem>> GetLibrariesAsync() =>
		(await Server.LocationService.GetLibrariesAsync()).Select(library => new ShellLibraryItem
		{
			FullPath = library.FullPath,
			AbsolutePath = library.AbsolutePath,
			RelativePath = library.RelativePath,
			DisplayName = library.DisplayName,
			IsPinned = library.IsPinned,
			DefaultSaveFolder = library.DefaultSaveFolder,
			Folders = library.Folders,
		}).ToArray();

	public async Task<IReadOnlyList<PinnedFolder>> GetPinnedFoldersAsync() =>
		(await Server.PinnedFoldersService.GetPinnedFoldersAsync())
			.Select(folder => new PinnedFolder(folder.Path, folder.Name, folder.Pidl, folder.IsPinned)).ToArray();

	public void InvalidatePinnedFolders() => Server.PinnedFoldersService.InvalidatePinnedFolders();

	public async Task<IReadOnlyList<ICloudProvider>> GetCloudProvidersAsync(int group) =>
		(await Server.DriveService.GetCloudProvidersAsync(group)).Select(provider => (ICloudProvider)new CloudProvider((CloudProviders)provider.Id)
		{
			Name = provider.Name,
			SyncFolder = provider.SyncFolder,
			IconData = provider.IconData.Length == 0 ? null : provider.IconData,
		}).ToArray();

	public async ValueTask DisposeAsync() => (await serverSession).Dispose();

	private static ShellNewEntry ToEntry(Server.ShellNewEntryInfo entry) => new()
	{
		Extension = entry.Extension,
		Name = entry.Name,
		Command = string.IsNullOrEmpty(entry.Command) ? null : entry.Command,
		Template = string.IsNullOrEmpty(entry.Template) ? null : entry.Template,
		IconData = entry.IconData,
		Data = entry.HasData ? entry.Data : null,
	};
}
#endif
