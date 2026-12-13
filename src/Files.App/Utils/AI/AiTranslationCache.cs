// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Files.App.Utils.AI
{
	[JsonSourceGenerationOptions(WriteIndented = true)]
	[JsonSerializable(typeof(Dictionary<string, string>))]
	internal sealed partial class AiCacheJsonContext : JsonSerializerContext
	{
	}

	/// <summary>
	/// Caches AI translations and summaries in memory, backed by a JSON file on disk.
	/// </summary>
	internal sealed class AiTranslationCache : IAiTranslationCache
	{
		private const int Capacity = 5000;

		private readonly string _filePath;
		private readonly LruCache<string, string> _cache = new(Capacity);

		public AiTranslationCache(string filePath)
		{
			ArgumentNullException.ThrowIfNull(filePath);

			_filePath = filePath;
			Load();
		}

		/// <inheritdoc/>
		public int Count => _cache.Count;

		/// <summary>
		/// Builds the cache key of a translated item name.
		/// </summary>
		public static string TranslationKey(string itemPath, string itemName, string language)
			=> $"tr|{itemPath}|{itemName}|{language}";

		/// <summary>
		/// Builds the cache key of an item summary.
		/// </summary>
		public static string SummaryKey(string itemPath, string language, DateTimeOffset modified)
			=> $"sum|{itemPath}|{language}|{modified.UtcTicks}";

		/// <inheritdoc/>
		public string? Get(string key)
			=> _cache.TryGetValue(key, out var value) ? value : null;

		/// <inheritdoc/>
		public void Set(string key, string value)
			=> _cache.Set(key, value);

		/// <inheritdoc/>
		public Task SaveAsync(CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Save();

			return Task.CompletedTask;
		}

		/// <inheritdoc/>
		public void Clear()
		{
			_cache.Clear();
			Save();
		}

		private void Load()
		{
			if (!SystemIO.File.Exists(_filePath))
				return;

			string json;
			try
			{
				json = SystemIO.File.ReadAllText(_filePath);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
			{
				// A cache that cannot be read right now must not fail the feature that uses it.
				return;
			}

			if (json.Length == 0)
				return;

			Dictionary<string, string>? entries;
			try
			{
				entries = JsonSerializer.Deserialize(json, AiCacheJsonContext.Default.DictionaryStringString);
			}
			catch (JsonException)
			{
				try
				{
					SystemIO.File.Move(_filePath, $"{_filePath}.corrupt-{DateTime.UtcNow.Ticks}");
				}
				catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
				{
					// Keeping the unreadable file is best effort: the cache still starts empty.
					App.Logger?.LogWarning(ex, "Could not back up the unreadable AI translation cache file '{FilePath}'.", _filePath);
				}

				return;
			}

			if (entries is null)
				return;

			foreach (var entry in entries)
			{
				// A null value would read back as a miss and be written back as null.
				if (entry.Value is not null)
					_cache.Set(entry.Key, entry.Value);
			}
		}

		private void Save()
		{
			var json = JsonSerializer.Serialize(_cache.ToDictionary(), AiCacheJsonContext.Default.DictionaryStringString);

			try
			{
				AtomicFile.WriteAllText(_filePath, json);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException)
			{
				// Persisting is best effort: a failed write must not break the caller.
				App.Logger?.LogWarning(ex, "Could not save the AI translation cache to '{FilePath}'.", _filePath);
			}
		}
	}
}
