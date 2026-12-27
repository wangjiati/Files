// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Runtime.InteropServices.Marshalling;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Files.App.Utils.Shell
{
	/// <summary>
	/// Represents a shell property that can be shown as a column in <see cref="DetailsLayoutPage"/>.
	/// </summary>
	/// <param name="IsDate">Whether the values are dates, which can be grouped by year, month or day.</param>
	public sealed record ShellPropertyColumnInfo(string Name, string DisplayName, double DefaultWidth, bool IsDate);

	/// <summary>
	/// Provides the shell properties that can be shown as columns: the ones Windows allows, and the ones the properties window or the preview pane show.
	/// </summary>
	public static class ShellPropertyCatalog
	{
		private const double PixelsPerCharacter = 7;
		private const double MinColumnWidth = 60;
		private const double MaxColumnWidth = 400;

		private static Task<IReadOnlyDictionary<string, ShellPropertyColumnInfo>>? _loadTask;
		private static readonly Lazy<Task<IReadOnlyDictionary<string, ShellPropertyColumnInfo>>> _allProperties =
			new(() => STATask.RunPooled(EnumerateAll, App.Logger));

		public static Task<IReadOnlyDictionary<string, ShellPropertyColumnInfo>> GetAsync()
		{
			return _loadTask ??= STATask.RunPooled(Enumerate, App.Logger);
		}

		public static Task<IReadOnlyDictionary<string, ShellPropertyColumnInfo>> GetAllAsync()
			=> _allProperties.Value;

		public static async Task<IReadOnlyDictionary<string, ShellPropertyColumnInfo>> GetAllAsync(string? path)
		{
			var registered = GetAllAsync();
			var columns = await ShellFolderColumns.GetAllAsync(path);
			var properties = await registered;
			if (columns.Count == 0)
				return properties;

			var result = new Dictionary<string, ShellPropertyColumnInfo>(properties, StringComparer.OrdinalIgnoreCase);
			foreach (var column in columns)
			{
				if (!result.TryGetValue(column.Id, out var info))
					result.Add(column.Id, new(column.Id, column.DisplayName, MinColumnWidth, false));
				else if (info.DisplayName == info.Name && column.DisplayName != column.Id)
					result[column.Id] = info with { DisplayName = column.DisplayName };
			}

			return result;
		}

		private static IReadOnlyDictionary<string, ShellPropertyColumnInfo> EnumerateAll()
		{
			var properties = new Dictionary<string, ShellPropertyColumnInfo>(StringComparer.OrdinalIgnoreCase);
			AddProperties(properties, PROPDESC_ENUMFILTER.PDEF_ALL, null, includeUnnamed: true);
			return properties;
		}

		private static unsafe IReadOnlyDictionary<string, ShellPropertyColumnInfo> Enumerate()
		{
			var properties = new Dictionary<string, ShellPropertyColumnInfo>();
			AddProperties(properties, PROPDESC_ENUMFILTER.PDEF_VIEWABLE, null);

			var shownPropertyIds = DetailsLayoutColumnGroups.ShownPropertyIds.Where(id => !properties.ContainsKey(id)).ToHashSet();
			if (shownPropertyIds.Count > 0)
				AddProperties(properties, PROPDESC_ENUMFILTER.PDEF_ALL, shownPropertyIds);

			return properties;
		}

		/// <param name="names">The properties to add, or null to add all that match the filter.</param>
		private static unsafe void AddProperties(Dictionary<string, ShellPropertyColumnInfo> properties, PROPDESC_ENUMFILTER filter, HashSet<string>? names, bool includeUnnamed = false)
		{
			var listId = typeof(IPropertyDescriptionList).GUID;
			if (PInvoke.PSEnumeratePropertyDescriptions(filter, &listId, out var listObject).Failed)
				return;

			if (listObject is not IPropertyDescriptionList list || list.GetCount(out uint count).Failed)
				return;

			var descriptionId = typeof(IPropertyDescription).GUID;
			for (uint i = 0; i < count; i++)
			{
				if (list.GetAt(i, &descriptionId, out void* descriptionPointer).Failed)
					continue;

				try
				{
					if (ComInterfaceMarshaller<IPropertyDescription>.ConvertToManaged(descriptionPointer) is { } description &&
						CreateInfo(description, includeUnnamed) is { } info &&
						names?.Contains(info.Name) is not false)
					{
						properties.TryAdd(info.Name, info);
					}
				}
				finally
				{
					ComInterfaceMarshaller<IPropertyDescription>.Free(descriptionPointer);
				}
			}
		}

		private static unsafe ShellPropertyColumnInfo? CreateInfo(IPropertyDescription description, bool includeUnnamed)
		{
			PWSTR name = default;
			PWSTR displayName = default;
			try
			{
				var nameText = description.GetCanonicalName(&name).Succeeded ? name.ToString() : null;
				if (string.IsNullOrEmpty(nameText))
				{
					PROPERTYKEY key = default;
					if (!includeUnnamed || description.GetPropertyKey(&key).Failed)
						return null;

					nameText = FormatKey(key);
				}

				var displayNameText = description.GetDisplayName(&displayName).Succeeded ? displayName.ToString() : null;
				if (string.IsNullOrEmpty(displayNameText))
				{
					if (!includeUnnamed)
						return null;

					displayNameText = nameText;
				}

				description.GetDefaultColumnWidth(out uint characters);

				var width = Math.Clamp(characters * PixelsPerCharacter + 24, MinColumnWidth, MaxColumnWidth);

				PROPDESC_DISPLAYTYPE displayType = default;
				description.GetDisplayType(&displayType);

				return new(nameText, displayNameText, width, displayType is PROPDESC_DISPLAYTYPE.PDDT_DATETIME);
			}
			finally
			{
				if (name.Value is not null)
					PInvoke.CoTaskMemFree(name);
				if (displayName.Value is not null)
					PInvoke.CoTaskMemFree(displayName);
			}
		}

		// A folder extension can expose a key without a registered canonical name.
		internal static string FormatKey(PROPERTYKEY key)
			=> string.Create(CultureInfo.InvariantCulture, $"{key.fmtid:B} {key.pid}");

		internal static bool TryParseKey(string id, out PROPERTYKEY key)
		{
			key = default;
			var separator = id.IndexOf(' ');
			return separator > 0 && Guid.TryParseExact(id.AsSpan(0, separator), "B", out key.fmtid) &&
				uint.TryParse(id.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out key.pid);
		}
	}
}
