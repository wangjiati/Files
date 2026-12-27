// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.Extensions.Logging;

namespace Files.App.Utils.Shell
{
	/// <summary>
	/// Represents a shell property value of an item, as displayed and as used for sorting.
	/// </summary>
	public readonly record struct ShellPropertyValue(string? Text, object? Value);

	/// <summary>
	/// Reads shell property values of items.
	/// </summary>
	public static class ShellPropertyReader
	{
		public static Task<Dictionary<string, ShellPropertyValue>> ReadAsync(string path, IReadOnlyList<string> propertyNames)
		{
			return STATask.RunPooled(() => Read(path, propertyNames), App.Logger);
		}

		/// <summary>
		/// Reads the values of many items on one thread. Items not read before cancellation get <see langword="null"/>.
		/// </summary>
		public static Task<Dictionary<string, ShellPropertyValue>?[]> ReadAsync(IReadOnlyList<string> paths, IReadOnlyList<string> propertyNames, CancellationToken token)
		{
			return STATask.RunPooled(() =>
			{
				var values = new Dictionary<string, ShellPropertyValue>?[paths.Count];
				for (var i = 0; i < paths.Count && !token.IsCancellationRequested; i++)
					values[i] = Read(paths[i], propertyNames, token);

				return values;
			}, App.Logger);
		}

		private static Dictionary<string, ShellPropertyValue> Read(string path, IReadOnlyList<string> propertyNames, CancellationToken token = default)
		{
			var values = new Dictionary<string, ShellPropertyValue>(propertyNames.Count);
			try
			{
				using var shellItem = new ShellItem(path);
				foreach (var name in propertyNames)
				{
					if (token.IsCancellationRequested)
						break;

					try
					{
						var properties = shellItem.Properties;
						if (ShellPropertyCatalog.TryParseKey(name, out var key))
						{
							properties.TryGetValue<object>(key, out var value);
							values[name] = new(properties.GetPropertyString(key), Normalize(value));
						}
						else
						{
							values[name] = new(properties.GetPropertyString(name), Normalize(properties[name]));
						}
					}
					catch (Exception ex)
					{
						App.Logger.LogDebug(ex, "Failed to read shell property {Property}.", name);
						values[name] = default;
					}
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogDebug(ex, "Failed to read shell properties for an item.");
				foreach (var name in propertyNames)
					values.TryAdd(name, default);
			}

			return values;
		}

		private static object? Normalize(object? value)
		{
			return value switch
			{
				System.Runtime.InteropServices.ComTypes.FILETIME fileTime => DateTimeOffset.FromFileTime(((long)fileTime.dwHighDateTime << 32) | (uint)fileTime.dwLowDateTime),
				string[] texts => string.Join("; ", texts),
				_ => value,
			};
		}
	}
}
