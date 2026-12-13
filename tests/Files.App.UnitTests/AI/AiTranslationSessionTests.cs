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
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			var session = new AiTranslationSession(new[] { folder, file }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			CollectionAssert.AreEqual(new[] { "docs", "a.txt" }, translationClient.Batches[0].ToArray());

			var folders = summaryClient.FolderBatches[0];
			Assert.AreEqual(1, folders.Count);
			Assert.AreEqual("docs", folders[0].Name);

			var expected = Directory.EnumerateFileSystemEntries(folderPath).Take(50).Select(Path.GetFileName).ToArray();
			Assert.AreEqual(50, folders[0].Children.Count);
			CollectionAssert.AreEqual(expected, folders[0].Children.ToArray());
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
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, cache, Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(0, translationClient.Batches.Count);
			Assert.AreEqual(0, summaryClient.FolderBatches.Count);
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
			var session = new AiTranslationSession(new[] { translated, pending }, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual(1, client.Batches[0].Count);
			Assert.AreEqual("todo.txt", client.Batches[0][0]);
			Assert.AreEqual("已完成", translated.TranslatedName);
			Assert.AreEqual("t0", pending.TranslatedName);
		}

		[TestMethod]
		public async Task StartAsync_NullTranslation_MarksItemError()
		{
			var items = CreateFiles(2);
			var client = new FakeAiClient();
			client.Handler = (names, _) => Task.FromResult(
				names.Select((_, index) => index == 0 ? null : (string?)$"t{index}").ToArray());
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			client.Handler = (names, _) => client.Batches.Count == 1
				? throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.", AiFailureKind.RequestFailed)
				: Task.FromResult(names.Select((_, index) => (string?)$"t{index}").ToArray());
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			translationClient.Handler = (_, _) => throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.", AiFailureKind.RequestFailed);
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), file.TranslatedNameError);
			Assert.IsNull(file.AiSummaryError);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);
			Assert.AreEqual(0, summaryClient.FolderBatches.Count);

			translationClient.Handler = (names, _) => Task.FromResult(
				names.Select((_, index) => (string?)$"t{index}").ToArray());

			await session.StartAsync();

			Assert.IsNull(file.TranslatedNameError);
			Assert.IsNull(file.AiSummaryError);
			Assert.IsNull(folder.TranslatedNameError);
			Assert.IsNull(folder.AiSummaryError);
			Assert.AreEqual("s0", folder.AiSummary);
		}

		[TestMethod]
		public async Task StartAsync_TranslationWithoutFolderSummary_ClearsEarlierSummaryError()
		{
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			translationClient.Handler = (_, _) => throw new AiClientException("The AI request failed with status code 503.", AiFailureKind.RequestFailed);
			var session = new AiTranslationSession(new[] { folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);

			translationClient.Handler = (names, _) => Task.FromResult(
				names.Select((_, index) => (string?)$"t{index}").ToArray());
			summaryClient.FolderHandler = (_, _) => Task.FromResult<string?[]>([null]);

			await session.StartAsync();

			Assert.AreEqual("t0", folder.TranslatedName);
			Assert.IsNull(folder.AiSummary);
			Assert.IsNull(folder.AiSummaryError);
		}

		[TestMethod]
		public async Task StartAsync_SummaryFailure_KeepsTranslationsAndMarksFolders()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			summaryClient.FolderHandler = (_, _) => throw new AiClientException("The AI service rejected the API key.", AiFailureKind.Unauthorized);
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual("t0", file.TranslatedName);
			Assert.AreEqual("t1", folder.TranslatedName);
			Assert.AreEqual(Strings.AiRequestUnauthorized.GetLocalizedResource(), folder.AiSummaryError);
			Assert.IsNull(folder.AiSummary);
			Assert.IsNull(file.AiSummaryError);
			Assert.AreEqual(2, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_WithoutSummaryClient_TranslatesFoldersWithoutSummaryRequest()
		{
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var translationClient = new FakeAiClient();
			var session = new AiTranslationSession(new[] { folder }, translationClient, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.IsFalse(session.CanSummarize);
			Assert.AreEqual(1, translationClient.Batches.Count);
			Assert.AreEqual(Language, translationClient.Languages[0]);
			Assert.AreEqual("t0", folder.TranslatedName);
			Assert.IsNull(folder.AiSummary);
			Assert.IsNull(folder.AiSummaryError);
		}

		[TestMethod]
		public async Task StartAsync_TranslationClientWithoutBatchLimit_SendsOneItemPerRequest()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient { MaxBatchSize = 0 };
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(3, client.Batches.Count);

			foreach (var batch in client.Batches)
				Assert.AreEqual(1, batch.Count);

			Assert.AreEqual(3, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_SummaryClientBatchLimit_SplitsFolderSummaries()
		{
			var folders = Enumerable.Range(0, 5)
				.Select(index => CreateFolder($@"C:\items\folder{index}", $"folder{index}"))
				.ToArray();
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient { MaxBatchSize = 2 };
			var session = new AiTranslationSession(folders, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, translationClient.Batches.Count);
			Assert.AreEqual(5, translationClient.Batches[0].Count);
			Assert.AreEqual(3, summaryClient.FolderBatches.Count);
			CollectionAssert.AreEqual(new[] { 2, 2, 1 }, summaryClient.FolderBatches.Select(batch => batch.Count).ToArray());
			CollectionAssert.AreEqual(new[] { "s0", "s1", "s0", "s1", "s0" }, folders.Select(folder => folder.AiSummary).ToArray());
		}

		[TestMethod]
		public async Task StartAsync_TimeoutWithoutCancellation_MarksBatchAndContinues()
		{
			var items = CreateFiles(25);
			var client = new FakeAiClient();
			client.Handler = (names, _) => client.Batches.Count == 1
				? Task.FromException<string?[]>(new TaskCanceledException("The request timed out."))
				: Task.FromResult(names.Select((_, index) => (string?)$"t{index}").ToArray());
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			var session = new AiTranslationSession(new[] { item }, client, null, cache, Language, () => true);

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
			client.Handler = (names, _) => Task.FromResult(
				names.Take(1).Select((_, index) => (string?)$"t{index}").ToArray());
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);

			foreach (var item in items)
			{
				Assert.IsNull(item.TranslatedName);
				Assert.AreEqual(Strings.AiReplyMismatch.GetLocalizedResource(), item.TranslatedNameError);
			}

			Assert.AreEqual(0, session.Done);
		}

		[TestMethod]
		public async Task Stop_CancelsInFlightRequestAndKeepsResults()
		{
			var items = CreateFiles(45);
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();
			client.Handler = async (names, cancellationToken) =>
			{
				if (client.Batches.Count == 1)
					return names.Select((_, index) => (string?)$"t{index}").ToArray();

				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return [];
			};
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			client.Handler = (names, _) => Task.FromResult(
				names.Select((_, index) => (string?)$"t{index}").ToArray());
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => isCurrent);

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
			client.Handler = (names, _) =>
			{
				// The list can be replaced while the request is in flight.
				session!.Stop();

				return Task.FromResult(names.Select((_, index) => (string?)$"t{index}").ToArray());
			};
			session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			var session = new AiTranslationSession(new[] { file }, client, null, new FakeAiTranslationCache(), Language, () => true);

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
			var session = new AiTranslationSession([], client, null, cache, Language, () => true);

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
			var session = new AiTranslationSession(items, new FakeAiClient(), null, new FakeAiTranslationCache(), Language, () => true);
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
			var summaryClient = new FakeAiClient();
			var session = new AiTranslationSession([], new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { textItem, binaryItem });

			Assert.AreEqual(2, summaryClient.Files.Count);
			Assert.AreEqual("the head of the file", summaryClient.Files[0].Head);
			Assert.IsNull(summaryClient.Files[1].Head);
			Assert.AreEqual("s0", textItem.AiSummary);
			Assert.AreEqual("s0", binaryItem.AiSummary);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_SetsPendingFlagAroundRequest()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var pendingDuringRequest = new List<bool>();
			var summaryClient = new FakeAiClient();
			summaryClient.OnCall = () => pendingDuringRequest.Add(file.IsAiSummaryPending);
			summaryClient.FileHandler = (_, _) => Task.FromResult("摘要");
			var session = new AiTranslationSession([], new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), Language, () => true);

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
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			summaryClient.FileHandler = async (_, cancellationToken) =>
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return string.Empty;
			};
			var session = new AiTranslationSession([], translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			var run = session.SummarizeFilesAsync(new[] { file });
			await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			// A second summary run and a translation run return without sending another request.
			await session.SummarizeFilesAsync(new[] { file });
			await session.StartAsync();
			Assert.AreEqual(1, summaryClient.Files.Count);
			Assert.AreEqual(0, translationClient.Batches.Count);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, summaryClient.Files.Count);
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
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();
			translationClient.Handler = async (_, cancellationToken) =>
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
				return [];
			};
			var session = new AiTranslationSession(items, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			var run = session.StartAsync();
			await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			// The translation run owns the session, so the summaries would be a second request chain.
			await session.SummarizeFilesAsync(new[] { file });

			Assert.AreEqual(1, translationClient.Batches.Count);
			Assert.AreEqual(0, summaryClient.Files.Count);
			Assert.IsNull(file.AiSummary);
			Assert.IsFalse(file.IsAiSummaryPending);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, translationClient.Batches.Count);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WhenTargetNoLongerCurrent_StopsBeforeTheNextFile()
		{
			var files = CreateFiles(2);
			var isCurrent = true;
			var summaryClient = new FakeAiClient();
			summaryClient.OnCall = () => isCurrent = false;
			var session = new AiTranslationSession([], new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), Language, () => isCurrent);

			await session.SummarizeFilesAsync(files);

			Assert.AreEqual(1, summaryClient.Files.Count);
			Assert.AreEqual("s0", files[0].AiSummary);
			Assert.IsNull(files[1].AiSummary);
			Assert.IsFalse(files[1].IsAiSummaryPending);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_StoppedWhileRequestIsInFlight_DoesNotWriteBackTheReply()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var summaryClient = new FakeAiClient();
			AiTranslationSession? session = null;
			summaryClient.FileHandler = (_, _) =>
			{
				// The list can be replaced while the request is in flight.
				session!.Stop();

				return Task.FromResult("摘要");
			};
			session = new AiTranslationSession([], new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { file });

			Assert.AreEqual(1, summaryClient.Files.Count);
			Assert.IsNull(file.AiSummary);
			Assert.IsNull(file.AiSummaryError);
			Assert.IsFalse(file.IsAiSummaryPending);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WithoutSummaryClient_SendsNoRequest()
		{
			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var session = new AiTranslationSession([], new FakeAiClient(), null, new FakeAiTranslationCache(), Language, () => true);

			await session.SummarizeFilesAsync(new[] { file });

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
			public List<IReadOnlyList<string>> Batches { get; } = [];

			public List<IReadOnlyList<AiFolderDescriptor>> FolderBatches { get; } = [];

			public List<AiFileDescriptor> Files { get; } = [];

			public List<string> Languages { get; } = [];

			public bool SupportsSummary { get; set; } = true;

			public int MaxBatchSize { get; set; } = 20;

			/// <summary>
			/// Runs when a request starts, before the handler.
			/// </summary>
			public Action? OnCall { get; set; }

			public Func<IReadOnlyList<string>, CancellationToken, Task<string?[]>> Handler { get; set; }
				= (names, _) => Task.FromResult(names.Select((_, index) => (string?)$"t{index}").ToArray());

			public Func<IReadOnlyList<AiFolderDescriptor>, CancellationToken, Task<string?[]>> FolderHandler { get; set; }
				= (folders, _) => Task.FromResult(folders.Select((_, index) => (string?)$"s{index}").ToArray());

			public Func<AiFileDescriptor, CancellationToken, Task<string>> FileHandler { get; set; }
				= (_, _) => Task.FromResult("s0");

			public async Task<IReadOnlyList<string?>> TranslateNamesAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken)
			{
				Batches.Add(names);
				Languages.Add(targetLanguage);
				OnCall?.Invoke();

				return await Handler(names, cancellationToken);
			}

			public async Task<IReadOnlyList<string?>> SummarizeFoldersAsync(IReadOnlyList<AiFolderDescriptor> folders, string targetLanguage, CancellationToken cancellationToken)
			{
				FolderBatches.Add(folders);
				Languages.Add(targetLanguage);
				OnCall?.Invoke();

				return await FolderHandler(folders, cancellationToken);
			}

			public async Task<string> SummarizeFileAsync(AiFileDescriptor file, string targetLanguage, CancellationToken cancellationToken)
			{
				Files.Add(file);
				Languages.Add(targetLanguage);
				OnCall?.Invoke();

				return await FileHandler(file, cancellationToken);
			}

			public Task TestAsync(string targetLanguage, CancellationToken cancellationToken)
				=> Task.CompletedTask;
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
