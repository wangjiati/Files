// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public partial class AiTranslationCacheTests
	{
		private const string FileName = "ai_translations.json";

		[TestMethod]
		public void Constructor_MissingFile_StartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var cache = new AiTranslationCache(Path.Combine(directory.Path, FileName));

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
		}

		[TestMethod]
		public void Constructor_CorruptFile_PreservesFileAndStartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, "{ not json");

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
			var backups = Directory.GetFiles(directory.Path, $"{FileName}.corrupt-*");
			Assert.AreEqual(1, backups.Length);
			Assert.AreEqual("{ not json", File.ReadAllText(backups[0]));
			Assert.IsFalse(File.Exists(path));
		}

		[TestMethod]
		public void Constructor_EmptyFile_StartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, string.Empty);

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
		}

		[TestMethod]
		public void Constructor_UnreadableFile_StartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, """{"a":"1"}""");
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("a"));
		}

		[TestMethod]
		public void Constructor_CorruptLockedFile_StartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, "{ not json");
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
		}

		[TestMethod]
		public void Constructor_CorruptUnmovableFile_StartsEmpty()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, "{ not json");
			// Sharing reads only keeps the file readable while making the backup rename fail.
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
		}

		[TestMethod]
		public void Constructor_NullJson_StartsEmptyWithoutBackup()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, "null");

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("missing"));
			Assert.AreEqual(0, Directory.GetFiles(directory.Path, $"{FileName}.corrupt-*").Length);
		}

		[TestMethod]
		public void Constructor_NullValue_IsNotCached()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			File.WriteAllText(path, """{"k": null}""");

			var cache = new AiTranslationCache(path);

			Assert.AreEqual(0, cache.Count);
			Assert.IsNull(cache.Get("k"));
		}

		[TestMethod]
		public void SetThenGet_ReturnsValueAndTranslationKeyFormat()
		{
			using var directory = new TemporaryDirectory();
			var cache = new AiTranslationCache(Path.Combine(directory.Path, FileName));
			var key = AiTranslationCache.TranslationKey(@"C:\a\docs", "docs", "zh-CN");

			cache.Set(key, "文档");

			Assert.AreEqual(@"tr|C:\a\docs|docs|zh-CN", key);
			Assert.AreEqual("文档", cache.Get(key));
			Assert.AreEqual(1, cache.Count);
		}

		[TestMethod]
		public void SummaryKey_UsesPathLanguageAndModifiedTicks()
		{
			var modified = new DateTimeOffset(2024, 11, 2, 10, 12, 0, TimeSpan.Zero);
			var key = AiTranslationCache.SummaryKey(@"C:\a\docs", "zh-CN", modified);

			Assert.AreEqual(@"sum|C:\a\docs|zh-CN|638661391200000000", key);
			Assert.AreNotEqual(key, AiTranslationCache.SummaryKey(@"C:\a\docs", "en-US", modified));
			Assert.AreNotEqual(key, AiTranslationCache.SummaryKey(@"C:\a\docs", "zh-CN", modified.AddTicks(1)));
		}

		[TestMethod]
		public void SummaryKey_NormalizesToUtc()
		{
			var utc = new DateTimeOffset(2024, 11, 2, 10, 12, 0, TimeSpan.Zero);
			var shifted = new DateTimeOffset(2024, 11, 2, 18, 12, 0, TimeSpan.FromHours(8));

			Assert.AreEqual(
				AiTranslationCache.SummaryKey(@"C:\a\docs", "zh-CN", utc),
				AiTranslationCache.SummaryKey(@"C:\a\docs", "zh-CN", shifted));
		}

		[TestMethod]
		public async Task SaveAsync_NewInstance_LoadsSavedEntries()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			var cache = new AiTranslationCache(path);
			var key = AiTranslationCache.TranslationKey(@"C:\a\docs", "docs", "zh-CN");
			cache.Set(key, "文档");

			await cache.SaveAsync();

			var reloaded = new AiTranslationCache(path);
			Assert.AreEqual(1, reloaded.Count);
			Assert.AreEqual("文档", reloaded.Get(key));
		}

		[TestMethod]
		public void Set_OverCapacity_KeepsAtMostFiveThousand()
		{
			using var directory = new TemporaryDirectory();
			var cache = new AiTranslationCache(Path.Combine(directory.Path, FileName));

			for (var index = 0; index < 5001; index++)
				cache.Set($"key-{index}", $"value-{index}");

			Assert.AreEqual(5000, cache.Count);
			Assert.IsNull(cache.Get("key-0"));
			Assert.AreEqual("value-5000", cache.Get("key-5000"));
		}

		[TestMethod]
		public async Task Clear_RemovesAllEntriesAndPersists()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			var cache = new AiTranslationCache(path);
			cache.Set("a", "1");
			cache.Set("b", "2");
			await cache.SaveAsync();

			cache.Clear();

			Assert.AreEqual(0, cache.Count);
			var reloaded = new AiTranslationCache(path);
			Assert.AreEqual(0, reloaded.Count);
			Assert.IsNull(reloaded.Get("a"));
		}

		[TestMethod]
		public async Task SaveAsync_UnwritablePath_DoesNotThrow()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			Directory.CreateDirectory(path);
			var cache = new AiTranslationCache(path);

			await cache.SaveAsync();

			Assert.AreEqual(0, cache.Count);
		}

		[TestMethod]
		public void Clear_UnwritablePath_DoesNotThrow()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, FileName);
			Directory.CreateDirectory(path);
			var cache = new AiTranslationCache(path);

			cache.Clear();

			Assert.AreEqual(0, cache.Count);
		}

		private sealed partial class TemporaryDirectory : IDisposable
		{
			public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Files.Tests.{Guid.NewGuid():N}");

			public TemporaryDirectory()
			{
				Directory.CreateDirectory(Path);
			}

			public void Dispose()
			{
				Directory.Delete(Path, true);
			}
		}
	}
}
