// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public partial class AiFileHeadReaderTests
	{
		[TestMethod]
		public async Task ReadHeadAsync_ReadsAtMostEightKilobytes()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, "large.txt");
			File.WriteAllBytes(path, Encoding.UTF8.GetBytes(new string('a', 20000)));

			var head = await AiFileHeadReader.ReadHeadAsync(path);

			Assert.IsNotNull(head);
			Assert.AreEqual(8192, head.Length);
		}

		[TestMethod]
		public async Task ReadHeadAsync_DecodesText()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, "notes.txt");
			File.WriteAllText(path, "héllo 世界", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

			var head = await AiFileHeadReader.ReadHeadAsync(path);

			// The shared text decoder consumes the byte order mark.
			Assert.AreEqual("héllo 世界", head);
		}

		[TestMethod]
		public async Task ReadHeadAsync_InvalidUtf8_DoesNotThrow()
		{
			using var directory = new TemporaryDirectory();
			var path = Path.Combine(directory.Path, "legacy.txt");
			File.WriteAllBytes(path, [0xC3, 0x28, 0x41, 0x42]);

			var head = await AiFileHeadReader.ReadHeadAsync(path);

			Assert.IsFalse(string.IsNullOrEmpty(head));
		}

		[TestMethod]
		public async Task ReadHeadAsync_MissingFile_ReturnsNull()
		{
			using var directory = new TemporaryDirectory();

			Assert.IsNull(await AiFileHeadReader.ReadHeadAsync(Path.Combine(directory.Path, "missing.txt")));
		}

		[TestMethod]
		public async Task ReadHeadAsync_DirectoryPath_ReturnsNull()
		{
			using var directory = new TemporaryDirectory();

			Assert.IsNull(await AiFileHeadReader.ReadHeadAsync(directory.Path));
		}

		[TestMethod]
		public void IsTextFile_MatchesWhitelist()
		{
			foreach (string extension in new[] { "", ".md", ".txt", ".json", ".cs", ".sql", ".log", ".yaml", ".yml", ".csv", ".html", ".htm", ".xml", ".gitignore" })
				Assert.IsTrue(AiFileHeadReader.IsTextFile(extension), extension);

			foreach (string extension in new[] { ".pdf", ".png", ".docx", ".mp4", ".zip" })
				Assert.IsFalse(AiFileHeadReader.IsTextFile(extension), extension);

			Assert.IsTrue(AiFileHeadReader.IsTextFile(".TXT"));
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
