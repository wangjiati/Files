// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.Mvvm.DependencyInjection;
using Files.App;
using Files.App.Data.Contracts;
using Files.App.Extensions;
using Files.App.Helpers;
using Files.App.Services.Settings;
using Files.App.Utils;
using Files.App.Utils.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public partial class AiTranslationSessionTests
	{
		private const string Language = "zh-CN";

		private static readonly DateTimeOffset Modified = new(2024, 11, 2, 10, 12, 0, TimeSpan.Zero);

		// The error text resolves a localized resource, whose static initializer needs
		// IFoldersSettingsService from the process-wide container (configurable exactly once).
		[ClassInitialize]
		public static void ClassInitialize(TestContext context)
		{
			if (IsServiceRegistered<IFoldersSettingsService>())
				return;

			var root = Path.Combine(Path.GetTempPath(), "files-ai-session-tests-" + Guid.NewGuid().ToString("N"));
			AppRuntime.Initialize(DistributionKind.Portable, root);
			Directory.CreateDirectory(AppRuntime.Current.SettingsDirectory);

			var userSettings = new UserSettingsService();
			try
			{
				Ioc.Default.ConfigureServices(new ServiceCollection()
					.AddSingleton<IUserSettingsService>(userSettings)
					.AddSingleton<ILayoutSettingsService>(new LayoutSettingsService(userSettings.GetSharingContext()))
					.AddSingleton<IFoldersSettingsService>(new FoldersSettingsService(userSettings.GetSharingContext()))
					.BuildServiceProvider());
			}
			catch (InvalidOperationException)
			{
				// Another class already configured the container
			}
		}

		[TestMethod]
		public async Task StartAsync_SplitsItemsIntoBatchesOfTwenty()
		{
			var items = CreateFiles(45);
			var client = new FakeAiClient();
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(3, client.Batches.Count);
			Assert.AreEqual(20, client.Batches[0].Count);
			Assert.AreEqual(20, client.Batches[1].Count);
			Assert.AreEqual(5, client.Batches[2].Count);
			Assert.AreEqual(45, session.Total);
			Assert.AreEqual(45, session.Done);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task StartAsync_FolderItemsCarryChildrenCappedAtFifty()
		{
			using var directory = new TemporaryDirectory();
			var folderPath = Path.Combine(directory.Path, "docs");
			Directory.CreateDirectory(folderPath);
			for (int index = 0; index < 60; index++)
				File.WriteAllText(Path.Combine(folderPath, $"child-{index:D2}.txt"), "x");

			var folder = CreateFolder(folderPath, "docs");
			var file = CreateFile(Path.Combine(directory.Path, "a.txt"), "a.txt");
			var client = new FakeAiClient();
			var session = new AiTranslationSession(new[] { folder, file }, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			var batch = client.Batches[0];
			Assert.AreEqual(2, batch.Count);
			Assert.AreEqual("docs", batch[0].Name);

			var expected = Directory.EnumerateFileSystemEntries(folderPath).Take(50).Select(Path.GetFileName).ToArray();
			Assert.AreEqual(50, batch[0].Children!.Count);
			CollectionAssert.AreEqual(expected, batch[0].Children!.ToArray());

			Assert.AreEqual("a.txt", batch[1].Name);
			Assert.IsNull(batch[1].Children);
		}

		[TestMethod]
		public async Task StartAsync_FillsFromCacheWithoutRequestingCachedItems()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var cache = new FakeAiTranslationCache();
			cache.Set(AiTranslationCache.TranslationKey(file.ItemPath!, "a.txt", Language), "甲");
			cache.Set(AiTranslationCache.TranslationKey(folder.ItemPath!, "docs", Language), "文档");
			cache.Set(AiTranslationCache.SummaryKey(folder.ItemPath!, Language, Modified), "文档夹");
			var client = new FakeAiClient();
			var session = new AiTranslationSession(new[] { file, folder }, client, cache, Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(0, client.Batches.Count);
			Assert.AreEqual("甲", file.TranslatedName);
			Assert.AreEqual("文档", folder.TranslatedName);
			Assert.AreEqual("文档夹", folder.AiSummary);
			Assert.AreEqual(2, session.Done);
			Assert.AreEqual(1, cache.SaveCount);
		}

		[TestMethod]
		public async Task StartAsync_SkipsItemsThatAlreadyHaveValues()
		{
			var translated = CreateFile(@"C:\items\done.txt", "done.txt");
			translated.TranslatedName = "已完成";
			var pending = CreateFile(@"C:\items\todo.txt", "todo.txt");
			var client = new FakeAiClient();
			var session = new AiTranslationSession(new[] { translated, pending }, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual(1, client.Batches[0].Count);
			Assert.AreEqual("todo.txt", client.Batches[0][0].Name);
			Assert.AreEqual("已完成", translated.TranslatedName);
			Assert.AreEqual("t0", pending.TranslatedName);
		}

		[TestMethod]
		public async Task StartAsync_NullTranslation_MarksItemError()
		{
			var items = CreateFiles(2);
			var client = new FakeAiClient();
			client.Handler = (_, batch, _) => Task.FromResult(
				batch.Select((_, index) => index == 0 ? null : (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.IsNull(items[0].TranslatedName);
			Assert.AreEqual(Strings.AiReplyMissingItem.GetLocalizedResource(), items[0].TranslatedNameError);
			Assert.IsFalse(string.IsNullOrEmpty(items[0].TranslatedNameError));
			Assert.AreEqual("t1", items[1].TranslatedName);
			Assert.IsNull(items[1].TranslatedNameError);
			Assert.AreEqual(1, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_BatchFailure_MarksBatchAndContinues()
		{
			var items = CreateFiles(25);
			var client = new FakeAiClient();
			client.Handler = (_, batch, _) => client.Batches.Count == 1
				? throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.")
				: Task.FromResult(
					batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(2, client.Batches.Count);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), items[0].TranslatedNameError);
			// Files have no summary request in this path, so a failed batch must not mark their summary column.
			Assert.IsNull(items[0].AiSummaryError);
			Assert.IsFalse(string.IsNullOrEmpty(items[0].TranslatedNameError));
			Assert.IsFalse(items[0].TranslatedNameError!.Contains("example.invalid"));
			Assert.IsNull(items[0].TranslatedName);
			Assert.AreEqual("t0", items[20].TranslatedName);
			Assert.IsNull(items[20].TranslatedNameError);
			Assert.AreEqual(5, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_AfterBatchFailure_RunSucceeds_FileHasNoSummaryErrorAndFolderErrorClears()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var client = new FakeAiClient();
			client.Handler = (_, _, _) => throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.");
			var session = new AiTranslationSession(new[] { file, folder }, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), file.TranslatedNameError);
			Assert.IsNull(file.AiSummaryError);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);

			client.Handler = (_, batch, _) => Task.FromResult(
				batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", $"s{index}")).ToArray());

			await session.StartAsync();

			Assert.IsNull(file.TranslatedNameError);
			Assert.IsNull(file.AiSummaryError);
			Assert.IsNull(folder.TranslatedNameError);
			Assert.IsNull(folder.AiSummaryError);
			Assert.AreEqual("s1", folder.AiSummary);
		}

		[TestMethod]
		public async Task StartAsync_TranslationWithoutFolderSummary_ClearsEarlierSummaryError()
		{
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var client = new FakeAiClient();
			client.Handler = (_, _, _) => throw new AiClientException("The AI request failed with status code 503.");
			var session = new AiTranslationSession(new[] { folder }, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);

			client.Handler = (_, batch, _) => Task.FromResult(
				batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());

			await session.StartAsync();

			Assert.AreEqual("t0", folder.TranslatedName);
			Assert.IsNull(folder.AiSummary);
			Assert.IsNull(folder.AiSummaryError);
		}

		[TestMethod]
		public async Task StartAsync_TimeoutWithoutCancellation_MarksBatchAndContinues()
		{
			var items = CreateFiles(25);
			var client = new FakeAiClient();
			client.Handler = (_, batch, _) => client.Batches.Count == 1
				? Task.FromException<AiReplyItem?[]>(new TaskCanceledException("The request timed out."))
				: Task.FromResult(
					batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(2, client.Batches.Count);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), items[0].TranslatedNameError);
			Assert.IsNull(items[0].TranslatedName);
			Assert.AreEqual("t0", items[20].TranslatedName);
			Assert.IsNull(items[20].TranslatedNameError);
			Assert.AreEqual(5, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_ItemWithoutPath_WritesItemWithoutCaching()
		{
			var item = CreateFile(string.Empty, "orphan.txt");
			var cache = new FakeAiTranslationCache();
			var client = new FakeAiClient();
			var session = new AiTranslationSession(new[] { item }, client, cache, Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("t0", item.TranslatedName);
			Assert.IsNull(item.TranslatedNameError);
			Assert.AreEqual(0, cache.Count);
		}

		[TestMethod]
		public async Task StartAsync_ReplyShorterThanBatch_MarksBatchWithoutPartialWriteBack()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient();
			client.Handler = (_, batch, _) => Task.FromResult(
				batch.Take(1).Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);

			foreach (var item in items)
			{
				Assert.IsNull(item.TranslatedName);
				Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), item.TranslatedNameError);
			}

			Assert.AreEqual(0, session.Done);
		}

		[TestMethod]
		public async Task Stop_CancelsInFlightRequestAndKeepsResults()
		{
			var items = CreateFiles(45);
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();
			client.Handler = async (_, batch, cancellationToken) =>
			{
				if (client.Batches.Count == 1)
					return batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray();

				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return [];
			};
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			var run = session.StartAsync();
			await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.IsRunning);
			Assert.AreEqual(2, client.Batches.Count);
			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[20].TranslatedName);
			Assert.IsNull(items[20].TranslatedNameError);
			Assert.AreEqual(20, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_WhenTargetNoLongerCurrent_StopsAtBatchBoundary()
		{
			var items = CreateFiles(40);
			var isCurrent = true;
			var client = new FakeAiClient();
			client.OnCall = () => isCurrent = false;
			client.Handler = (_, batch, _) => Task.FromResult(
				batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => isCurrent);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[20].TranslatedName);
			Assert.AreEqual(20, session.Done);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task StartAsync_StoppedWhileRequestIsInFlight_DoesNotWriteBackTheReply()
		{
			var items = CreateFiles(1);
			var client = new FakeAiClient();
			AiTranslationSession? session = null;
			client.Handler = (_, batch, _) =>
			{
				// The list can be replaced while the request is in flight.
				session!.Stop();

				return Task.FromResult(
					batch.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", null)).ToArray());
			};
			session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsNull(items[0].TranslatedName);
			Assert.IsNull(items[0].TranslatedNameError);
			Assert.AreEqual(0, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_FileWithOnDemandSummaryError_KeepsTheFailure()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			file.AiSummaryError = Strings.AiRequestFailed.GetLocalizedResource();
			var client = new FakeAiClient();
			var session = new AiTranslationSession(new[] { file }, client, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("t0", file.TranslatedName);
			Assert.IsNull(file.TranslatedNameError);
			// The batch path sends no summary request for files, so it must not clear a failure of the on-demand path.
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), file.AiSummaryError);
		}

		[TestMethod]
		public async Task StartAsync_EmptyItems_SendsNoRequests()
		{
			var client = new FakeAiClient();
			var cache = new FakeAiTranslationCache();
			var session = new AiTranslationSession([], client, cache, Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(0, client.Batches.Count);
			Assert.AreEqual(0, session.Total);
			Assert.AreEqual(0, session.Done);
			Assert.IsFalse(session.IsRunning);
			Assert.AreEqual(1, cache.SaveCount);
		}

		[TestMethod]
		public async Task StartAsync_RaisesProgressOncePerBatch()
		{
			var items = CreateFiles(45);
			var session = new AiTranslationSession(items, new FakeAiClient(), new FakeAiTranslationCache(), Language, () => true);
			var done = new List<int>();
			session.ProgressChanged += (_, _) => done.Add(session.Done);

			await session.StartAsync();

			CollectionAssert.AreEqual(new[] { 20, 40, 45 }, done);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_ReadsHeadOnlyForTextFiles()
		{
			using var directory = new TemporaryDirectory();
			var textPath = Path.Combine(directory.Path, "notes.txt");
			File.WriteAllText(textPath, "the head of the file");
			var binaryPath = Path.Combine(directory.Path, "picture.png");
			File.WriteAllBytes(binaryPath, [1, 2, 3, 4]);

			var textItem = CreateFile(textPath, "notes.txt");
			var binaryItem = CreateFile(binaryPath, "picture.png");
			var client = new FakeAiClient();
			var session = new AiTranslationSession([], client, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { textItem, binaryItem });

			Assert.AreEqual(2, client.Batches.Count);
			Assert.AreEqual(AiPromptKind.SummarizeFiles, client.Kinds[0]);
			Assert.AreEqual(AiPromptKind.SummarizeFiles, client.Kinds[1]);
			Assert.AreEqual("the head of the file", client.Batches[0][0].Head);
			Assert.IsNull(client.Batches[1][0].Head);
			Assert.AreEqual("s0", textItem.AiSummary);
			Assert.AreEqual("s0", binaryItem.AiSummary);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_SetsPendingFlagAroundRequest()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var pendingDuringRequest = new List<bool>();
			var client = new FakeAiClient();
			client.OnCall = () => pendingDuringRequest.Add(file.IsAiSummaryPending);
			client.Handler = (_, _, _) => Task.FromResult(new AiReplyItem?[] { new AiReplyItem(string.Empty, "摘要") });
			var session = new AiTranslationSession([], client, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { file });

			CollectionAssert.AreEqual(new[] { true }, pendingDuringRequest);
			Assert.IsFalse(file.IsAiSummaryPending);
			Assert.AreEqual("摘要", file.AiSummary);
			Assert.IsNull(file.AiSummaryError);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WhileRunning_SecondRunReturnsAndStopCancels()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();
			client.Handler = async (_, _, cancellationToken) =>
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return [];
			};
			var session = new AiTranslationSession([], client, new FakeAiTranslationCache(), Language, () => true);

			var run = session.SummarizeFilesAsync(new[] { file });
			await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			// A second summary run and a translation run return without sending another request.
			await session.SummarizeFilesAsync(new[] { file });
			await session.StartAsync();
			Assert.AreEqual(1, client.Batches.Count);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsFalse(session.IsRunning);
			Assert.IsNull(file.AiSummaryError);
			Assert.IsFalse(file.IsAiSummaryPending);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WhileTranslating_ReturnsWithoutRequest()
		{
			var items = CreateFiles(1);
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();
			client.Handler = async (_, _, cancellationToken) =>
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return [];
			};
			var session = new AiTranslationSession(items, client, new FakeAiTranslationCache(), Language, () => true);

			var run = session.StartAsync();
			await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			// The translation run owns the session, so the summaries would be a second request chain.
			await session.SummarizeFilesAsync(new[] { file });

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsNull(file.AiSummary);
			Assert.IsFalse(file.IsAiSummaryPending);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WhenTargetNoLongerCurrent_StopsBeforeTheNextFile()
		{
			var files = CreateFiles(2);
			var isCurrent = true;
			var client = new FakeAiClient();
			client.OnCall = () => isCurrent = false;
			var session = new AiTranslationSession([], client, new FakeAiTranslationCache(), Language, () => isCurrent);

			await session.SummarizeFilesAsync(files);

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("s0", files[0].AiSummary);
			Assert.IsNull(files[1].AiSummary);
			Assert.IsFalse(files[1].IsAiSummaryPending);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_StoppedWhileRequestIsInFlight_DoesNotWriteBackTheReply()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var client = new FakeAiClient();
			AiTranslationSession? session = null;
			client.Handler = (_, _, _) =>
			{
				// The list can be replaced while the request is in flight.
				session!.Stop();

				return Task.FromResult(new AiReplyItem?[] { new AiReplyItem(string.Empty, "摘要") });
			};
			session = new AiTranslationSession([], client, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { file });

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsNull(file.AiSummary);
			Assert.IsNull(file.AiSummaryError);
			Assert.IsFalse(file.IsAiSummaryPending);
		}

		private static bool IsServiceRegistered<TService>()
		{
			try
			{
				return Ioc.Default.GetService(typeof(TService)) is not null;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}

		private static ListedItem CreateFile(string path, string name)
			=> CreateItem(path, name, StorageItemTypes.File);

		private static ListedItem CreateFolder(string path, string name)
			=> CreateItem(path, name, StorageItemTypes.Folder);

		private static ListedItem CreateItem(string path, string name, StorageItemTypes attribute)
			=> new()
			{
				ItemPath = path,
				ItemNameRaw = name,
				PrimaryItemAttribute = attribute,
				ItemDateModifiedReal = Modified,
			};

		private static ListedItem[] CreateFiles(int count)
			=> Enumerable.Range(0, count).Select(index => CreateFile($@"C:\items\{index}.txt", $"{index}.txt")).ToArray();

		private sealed class FakeAiClient : IAiClient
		{
			public List<AiPromptKind> Kinds { get; } = [];

			public List<IReadOnlyList<AiPromptItem>> Batches { get; } = [];

			/// <summary>
			/// Runs when a request starts, before the handler.
			/// </summary>
			public Action? OnCall { get; set; }

			public Func<AiPromptKind, IReadOnlyList<AiPromptItem>, CancellationToken, Task<AiReplyItem?[]>> Handler { get; set; }
				= (_, items, _) => Task.FromResult(
					items.Select((_, index) => (AiReplyItem?)new AiReplyItem($"t{index}", $"s{index}")).ToArray());

			public async Task<IReadOnlyList<AiReplyItem?>> CompleteAsync(AiPromptKind kind, IReadOnlyList<AiPromptItem> items, CancellationToken cancellationToken)
			{
				Kinds.Add(kind);
				Batches.Add(items);
				OnCall?.Invoke();

				return await Handler(kind, items, cancellationToken);
			}
		}

		private sealed class FakeAiTranslationCache : IAiTranslationCache
		{
			private readonly Dictionary<string, string> _entries = [];

			public int SaveCount { get; private set; }

			public int Count => _entries.Count;

			public string? Get(string key)
				=> _entries.TryGetValue(key, out var value) ? value : null;

			public void Set(string key, string value)
				=> _entries[key] = value;

			public Task SaveAsync(CancellationToken cancellationToken = default)
			{
				SaveCount++;

				return Task.CompletedTask;
			}

			public void Clear()
				=> _entries.Clear();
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
