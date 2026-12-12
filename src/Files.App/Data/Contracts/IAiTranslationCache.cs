// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAiTranslationCache
	{
		/// <summary>
		/// Gets the cached value for the key, or <see langword="null"/> when the key is not cached.
		/// </summary>
		string? Get(string key);

		/// <summary>
		/// Caches the value for the key.
		/// </summary>
		void Set(string key, string value);

		/// <summary>
		/// Writes the cached entries to disk.
		/// </summary>
		Task SaveAsync(CancellationToken cancellationToken = default);

		/// <summary>
		/// Removes the cached entries and writes the empty cache to disk.
		/// </summary>
		void Clear();

		/// <summary>
		/// Gets the number of cached entries.
		/// </summary>
		int Count { get; }
	}
}
