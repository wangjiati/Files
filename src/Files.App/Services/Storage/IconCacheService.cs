// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.App.Helpers;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Files.App.Services
{
	internal sealed class IconCacheService : IIconCacheService
	{
		// Both caches are LRU-bounded; a DPI or size change simply ages old keys out instead of growing forever.
		private const int MaxCachedIcons = 1024;

		private readonly LruCache<string, byte[]?> _cache = new(MaxCachedIcons);
		private readonly LruCache<string, BitmapImage> _imageCache = new(MaxCachedIcons);

		private static string GetIconKey(string? extension, bool isFolder, uint size)
			=> $"{(isFolder ? ":folder:" : (extension?.ToLowerInvariant() ?? ":noext:"))}:{size}:{App.AppModel.AppWindowDPI}";

		public async Task<byte[]?> GetIconAsync(string? itemPath, string? extension, bool isFolder, uint size)
		{
			var key = GetIconKey(extension, isFolder, size);

			if (_cache.TryGetValue(key, out var cached))
				return cached;

			var scaledSize = size * App.AppModel.AppWindowDPI;
			var pixels = new[] { 16, 24, 32, 48, 64, 96, 128, 256 }.FirstOrDefault(value => value >= scaledSize, 256);
			byte[]? icon;
			try
			{
				var buffer = await Server.IconService.GetGenericIconAsync(extension ?? string.Empty, isFolder, pixels);
				icon = buffer.Length == 0 ? null : buffer.ToArray();
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// The server can answer with a fault of its own, which arrives as something else than a
				// COMException: an icon that cannot be loaded must not reach the caller
				App.Logger.LogInformation("Could not load a generic icon from the server.{NewLine}{Error}", Environment.NewLine, ex);
				return null;
			}

			_cache.Set(key, icon);
			return icon;
		}

		public async Task<BitmapImage?> GetIconImageAsync(string? itemPath, string? extension, bool isFolder, uint size)
		{
			// BitmapImage has thread affinity, so only the main window's dispatcher may use this cache
			if (DispatcherQueue.GetForCurrentThread() is null)
				return null;

			var key = GetIconKey(extension, isFolder, size);
			if (_imageCache.TryGetValue(key, out var cached))
				return cached;

			var data = await GetIconAsync(itemPath, extension, isFolder, size);
			if (data is null)
				return null;

			var image = await data.ToBitmapAsync();
			if (image is not null)
				_imageCache.Set(key, image);

			return image;
		}

		public bool TryGetCachedIconImage(string? extension, bool isFolder, uint size, out BitmapImage? image)
		{
			image = null;
			if (DispatcherQueue.GetForCurrentThread() is null)
				return false;

			return _imageCache.TryGetValue(GetIconKey(extension, isFolder, size), out image);
		}

		public void Clear()
		{
			_cache.Clear();
			_imageCache.Clear();
		}
	}
}
