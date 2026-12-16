// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// Represents manager for the database of layout preferences.
	/// </summary>
	public class LayoutPreferencesDatabaseManager
	{
		// Fields
		private static readonly Lazy<ILayoutPreferencesDatabase> dbInstance = new(() => new LayoutPreferencesDatabase());
		private int revision;

		/// <summary>
		/// Gets a value that changes whenever stored layout preferences are modified, imported or reset.
		/// </summary>
		public int Revision => Volatile.Read(ref revision);

		// Methods
		public LayoutPreferencesItem? GetPreferences(string filePath, ulong? frn = null)
		{
			return dbInstance.Value.GetPreferences(filePath, frn);
		}

		public void SetPreferences(string filePath, ulong? frn, LayoutPreferencesItem? preferencesItem)
		{
			dbInstance.Value.SetPreferences(filePath, frn, preferencesItem);
			Interlocked.Increment(ref revision);
		}

		public void ResetAll()
		{
			dbInstance.Value.ResetAll();
			Interlocked.Increment(ref revision);
		}

		public void Import(string json)
		{
			dbInstance.Value.Import(json);
			Interlocked.Increment(ref revision);
		}

		public string Export()
		{
			return dbInstance.Value.Export();
		}
	}
}
