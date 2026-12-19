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
using System.Runtime.CompilerServices;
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
					.AddSingleton<IFileTagsSettingsService>(new FileTagsSettingsService())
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
		public async Task StartAsync_EmptyTranslation_MarksItemError()
		{
			var items = CreateFiles(2);
			var client = new FakeAiClient();
			client.Handler = (_, cancellationToken) => Items([string.Empty, "t1"], cancellationToken);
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
			client.Handler = (names, cancellationToken) => client.Batches.Count == 1
				? throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.", AiFailureKind.RequestFailed)
				: Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);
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
			summaryClient.FolderHandler = (_, _) => throw new AiClientException("The AI request to https://example.invalid/v1/chat/completions failed with status code 503.", AiFailureKind.RequestFailed);
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), file.TranslatedNameError);
			Assert.IsNull(file.AiSummaryError);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.TranslatedNameError);
			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);
			// The summary chain asks for its own results, so a failed translation does not hide the summary request.
			Assert.AreEqual(1, summaryClient.FolderBatches.Count);

			translationClient.Handler = (names, cancellationToken) => Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);
			summaryClient.FolderHandler = (folders, cancellationToken) => Items(folders.Select((_, index) => (string?)$"s{index}"), cancellationToken);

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
			summaryClient.FolderHandler = (_, _) => throw new AiClientException("The AI request failed with status code 503.", AiFailureKind.RequestFailed);
			var session = new AiTranslationSession(new[] { folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), folder.AiSummaryError);

			translationClient.Handler = (names, cancellationToken) => Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);
			summaryClient.FolderHandler = (_, cancellationToken) => Items([], cancellationToken);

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
			client.Handler = (names, cancellationToken) => client.Batches.Count == 1
				? throw new TaskCanceledException("The request timed out.")
				: Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);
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
		public async Task StartAsync_ReplyShorterThanBatch_KeepsDeliveredItemsAndMarksTheRest()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient();
			client.Handler = (_, cancellationToken) => ItemsThenThrow(
				["t0"],
				new AiClientException("The AI reply did not contain one translation per item.", AiFailureKind.ReplyMismatch),
				cancellationToken);
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[0].TranslatedNameError);

			foreach (var item in items.Skip(1))
			{
				Assert.IsNull(item.TranslatedName);
				Assert.AreEqual(Strings.AiReplyMismatch.GetLocalizedResource(), item.TranslatedNameError);
			}

			Assert.AreEqual(1, session.Done);
		}

		[TestMethod]
		public async Task Stop_CancelsInFlightRequestAndKeepsResults()
		{
			var items = CreateFiles(45);
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				if (client.Batches.Count == 1)
				{
					await foreach (var item in Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken))
						yield return item;

					yield break;
				}

				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);
			}

			client.Handler = Handler;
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

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				await foreach (var item in Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken))
					yield return item;

				isCurrent = false;
			}

			client.Handler = Handler;
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => isCurrent);

			await session.StartAsync();

			Assert.AreEqual(1, client.Batches.Count);
			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[20].TranslatedName);
			Assert.AreEqual(20, session.Done);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task StartAsync_WhenTargetNoLongerCurrent_StopsSummaryChainBeforeTheNextItem()
		{
			var folders = Enumerable.Range(0, 3)
				.Select(index => CreateFolder($@"C:\items\folder{index}", $"folder{index}"))
				.ToArray();
			var isCurrent = true;
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<AiFolderDescriptor> descriptors, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				yield return new AiStreamItem(0, "s0");
				isCurrent = false;

				yield return new AiStreamItem(1, "s1");
				yield return new AiStreamItem(2, "s2");
			}

			summaryClient.FolderHandler = Handler;
			var session = new AiTranslationSession(folders, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => isCurrent);

			await session.StartAsync();

			Assert.AreEqual(1, summaryClient.FolderBatches.Count);
			Assert.AreEqual("s0", folders[0].AiSummary);
			Assert.IsNull(folders[1].AiSummary);
			Assert.IsNull(folders[2].AiSummary);
			Assert.IsNull(folders[1].AiSummaryError);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task StartAsync_StoppedWhileRequestIsInFlight_DoesNotWriteBackTheReply()
		{
			var items = CreateFiles(1);
			var client = new FakeAiClient();
			AiTranslationSession? session = null;
			client.Handler = (names, cancellationToken) =>
			{
				// The list can be replaced while the request is in flight.
				session!.Stop();

				return Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);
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
		public async Task StartAsync_ThrottlesProgressAndReportsTheFinalCount()
		{
			var items = CreateFiles(45);
			var session = new AiTranslationSession(items, new FakeAiClient(), null, new FakeAiTranslationCache(), Language, () => true);
			var done = new List<int>();
			session.ProgressChanged += (_, _) => done.Add(session.Done);

			await session.StartAsync();

			Assert.IsTrue(done.Count < items.Length, $"The progress event fired {done.Count} times for {items.Length} items.");
			Assert.AreEqual(items.Length, done[^1]);
			Assert.AreEqual(items.Length, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_WritesEachTranslationAsItArrives()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient();

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				yield return new AiStreamItem(2, "t2");
				await Task.Yield();
				yield return new AiStreamItem(0, "t0");
				await Task.Yield();
				yield return new AiStreamItem(1, "t1");
			}

			client.Handler = Handler;
			var cache = new FakeAiTranslationCache();
			var session = new AiTranslationSession(items, client, null, cache, Language, () => true);

			await session.StartAsync();

			// The cache is written as each item arrives, so it holds the order of the write-back.
			CollectionAssert.AreEqual(new[] { "t2", "t0", "t1" }, cache.Written.ToArray());
			CollectionAssert.AreEqual(new[] { "t0", "t1", "t2" }, items.Select(item => item.TranslatedName).ToArray());
			Assert.AreEqual(3, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_OutOfRangeReplyIndex_IsSkipped()
		{
			var items = CreateFiles(2);
			var client = new FakeAiClient();

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				yield return new AiStreamItem(7, "越界");
				yield return new AiStreamItem(-1, "越界");
				yield return new AiStreamItem(1, "t1");
			}

			client.Handler = Handler;
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual("t1", items[1].TranslatedName);
			Assert.IsNull(items[1].TranslatedNameError);
			Assert.IsNull(items[0].TranslatedName);
			Assert.AreEqual(Strings.AiReplyMissingItem.GetLocalizedResource(), items[0].TranslatedNameError);
			Assert.AreEqual(1, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_SummaryChainRunsInParallelWhenClientProvided()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var translationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();

			// Each chain waits for the other one to start, which only a run of both chains side by side can satisfy.
			async IAsyncEnumerable<AiStreamItem> TranslationHandler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				translationStarted.TrySetResult();
				await summaryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

				await foreach (var item in Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken))
					yield return item;
			}

			async IAsyncEnumerable<AiStreamItem> SummaryHandler(IReadOnlyList<AiFolderDescriptor> folders, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				summaryStarted.TrySetResult();
				await translationStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

				await foreach (var item in Items(folders.Select((_, index) => (string?)$"s{index}"), cancellationToken))
					yield return item;
			}

			translationClient.Handler = TranslationHandler;
			summaryClient.FolderHandler = SummaryHandler;
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));

			Assert.AreEqual(1, translationClient.Batches.Count);
			Assert.AreEqual(1, summaryClient.FolderBatches.Count);
			Assert.AreEqual("t0", file.TranslatedName);
			Assert.AreEqual("t1", folder.TranslatedName);
			Assert.AreEqual("s0", folder.AiSummary);
		}

		[TestMethod]
		public async Task StartAsync_ItemsNotEmitted_GetMissingItemError()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient();
			client.Handler = (_, cancellationToken) => Items(["t0"], cancellationToken);
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[0].TranslatedNameError);

			foreach (var item in items.Skip(1))
			{
				Assert.IsNull(item.TranslatedName);
				Assert.AreEqual(Strings.AiReplyMissingItem.GetLocalizedResource(), item.TranslatedNameError);
			}

			Assert.AreEqual(1, session.Done);
		}

		[TestMethod]
		public async Task StartAsync_StreamFailureAfterSomeItems_KeepsResultsAndMarksRest()
		{
			var items = CreateFiles(3);
			var client = new FakeAiClient();
			client.Handler = (_, cancellationToken) => ItemsThenThrow(
				["t0"],
				new AiClientException("The AI reply could not be read.", AiFailureKind.RequestFailed),
				cancellationToken);
			var session = new AiTranslationSession(items, client, null, new FakeAiTranslationCache(), Language, () => true);

			await session.StartAsync();

			Assert.AreEqual("t0", items[0].TranslatedName);
			Assert.IsNull(items[0].TranslatedNameError);

			foreach (var item in items.Skip(1))
			{
				Assert.IsNull(item.TranslatedName);
				Assert.AreEqual(Strings.AiRequestFailed.GetLocalizedResource(), item.TranslatedNameError);
			}

			Assert.AreEqual(1, session.Done);
		}

		[TestMethod]
		public async Task Stop_CancelsBothChainsAndKeepsResults()
		{
			var file = CreateFile(@"C:\items\a.txt", "a.txt");
			var folder = CreateFolder(@"C:\items\docs", "docs");
			var translationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var translationCancelled = false;
			var summaryCancelled = false;
			var translationClient = new FakeAiClient();
			var summaryClient = new FakeAiClient();

			async IAsyncEnumerable<AiStreamItem> TranslationHandler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				yield return new AiStreamItem(0, "t0");
				translationStarted.TrySetResult();

				try
				{
					await Task.Delay(Timeout.Infinite, cancellationToken);
				}
				catch (OperationCanceledException)
				{
					translationCancelled = true;
					throw;
				}
			}

			async IAsyncEnumerable<AiStreamItem> SummaryHandler(IReadOnlyList<AiFolderDescriptor> folders, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				yield return new AiStreamItem(0, "s0");
				summaryStarted.TrySetResult();

				try
				{
					await Task.Delay(Timeout.Infinite, cancellationToken);
				}
				catch (OperationCanceledException)
				{
					summaryCancelled = true;
					throw;
				}
			}

			translationClient.Handler = TranslationHandler;
			summaryClient.FolderHandler = SummaryHandler;
			var session = new AiTranslationSession(new[] { file, folder }, translationClient, summaryClient, new FakeAiTranslationCache(), Language, () => true);

			var run = session.StartAsync();
			await Task.WhenAll(translationStarted.Task, summaryStarted.Task).WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsTrue(session.IsRunning);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.IsRunning);
			Assert.IsTrue(translationCancelled);
			Assert.IsTrue(summaryCancelled);
			Assert.AreEqual("t0", file.TranslatedName);
			Assert.AreEqual("s0", folder.AiSummary);
			Assert.IsNull(file.TranslatedNameError);
			Assert.IsNull(folder.AiSummaryError);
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

			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, cancellationToken);

				yield break;
			}

			translationClient.Handler = Handler;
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

		[TestMethod]
		public async Task StartAsync_WithLiveSource_TranslatesItemsThatAppearLater()
		{
			var first = CreateFile(@"C:\items\a.txt", "a.txt");
			var second = CreateFile(@"C:\items\b.txt", "b.txt");
			var source = new FakeItemSource();
			source.Push(AsList(first));
			var client = new FakeAiClient();
			var session = CreateLiveSession(source, client, null, new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();
			await WaitUntilAsync(() => first.TranslatedName is not null, "The item the source held at the start was not translated.");

			source.Push(AsList(first, second));
			await WaitUntilAsync(() => second.TranslatedName is not null, "The item the source drew later was not translated.");

			Assert.AreEqual("t0", second.TranslatedName);
			Assert.AreEqual(2, session.Total);
			Assert.IsTrue(session.IsRunning);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));
		}

		[TestMethod]
		public async Task StartAsync_WithLiveSource_FillsNewItemsFromCacheWithoutRequestingThem()
		{
			var first = CreateFile(@"C:\items\a.txt", "a.txt");
			var second = CreateFile(@"C:\items\b.txt", "b.txt");
			var cache = new FakeAiTranslationCache();
			cache.Set(AiTranslationCache.TranslationKey(second.ItemPath!, "b.txt", Language), "乙");
			var source = new FakeItemSource();
			source.Push(AsList(first));
			var client = new FakeAiClient();
			var session = CreateLiveSession(source, client, null, cache, () => true);
			var progress = new List<(int Done, int Total)>();
			session.ProgressChanged += (_, _) => progress.Add((session.Done, session.Total));

			var run = session.StartAsync();
			await WaitUntilAsync(() => first.TranslatedName is not null, "The item the source held at the start was not translated.");

			source.Push(AsList(first, second));
			await WaitUntilAsync(() => second.TranslatedName is not null, "The item the source drew later was not filled from the cache.");

			Assert.AreEqual("乙", second.TranslatedName);
			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsFalse(client.Batches.Any(batch => batch.Contains("b.txt")));

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			// No request reports the cached item, so the last event has to carry it already.
			Assert.AreEqual((2, 2), progress[^1]);
		}

		[TestMethod]
		public async Task StartAsync_WithLiveSource_ReportsItemsTheCacheFilledWithoutARequest()
		{
			var first = CreateFile(@"C:\items\a.txt", "a.txt");
			var second = CreateFile(@"C:\items\b.txt", "b.txt");
			var cache = new FakeAiTranslationCache();
			cache.Set(AiTranslationCache.TranslationKey(first.ItemPath!, "a.txt", Language), "甲");
			cache.Set(AiTranslationCache.TranslationKey(second.ItemPath!, "b.txt", Language), "乙");
			var source = new FakeItemSource();
			source.Push(AsList(first, second));
			var client = new FakeAiClient();
			var session = CreateLiveSession(source, client, null, cache, () => true);
			var progress = new List<(int Done, int Total)>();
			session.ProgressChanged += (_, _) => progress.Add((session.Done, session.Total));

			var run = session.StartAsync();
			await WaitUntilAsync(() => cache.SaveCount >= 1, "The session did not save the cache after it took in the items.");

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			// The cache filled every item, so no request reports them; the round itself has to.
			Assert.AreEqual(0, client.Batches.Count);
			Assert.IsTrue(progress.Count > 0, "The session reported no progress for the items the cache filled.");
			Assert.AreEqual((2, 2), progress[^1]);
		}

		[TestMethod]
		public async Task StartAsync_WithLiveSource_SavesTheCacheWhenCaughtUpAndWhenStopped()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var source = new FakeItemSource();
			source.Push(AsList(item));
			var cache = new FakeAiTranslationCache();
			var session = CreateLiveSession(source, new FakeAiClient(), null, cache, () => true);

			var run = session.StartAsync();
			await WaitUntilAsync(() => cache.SaveCount >= 1, "The session did not save the cache after it caught up.");

			int saveCount = cache.SaveCount;

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(saveCount + 1, cache.SaveCount);
		}

		[TestMethod]
		public async Task StartAsync_WithLiveSource_StopsWhenTheTargetIsNoLongerCurrent()
		{
			var first = CreateFile(@"C:\items\a.txt", "a.txt");
			var second = CreateFile(@"C:\items\b.txt", "b.txt");
			var source = new FakeItemSource();
			source.Push(AsList(first));
			var client = new FakeAiClient();
			var isCurrent = true;
			var session = CreateLiveSession(source, client, null, new FakeAiTranslationCache(), () => isCurrent);

			var run = session.StartAsync();
			await WaitUntilAsync(() => first.TranslatedName is not null, "The item the source held at the start was not translated.");

			isCurrent = false;
			source.Push(AsList(first, second));

			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, client.Batches.Count);
			Assert.IsNull(second.TranslatedName);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WithLiveSource_QueuesFilesWhileTranslating()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var source = new FakeItemSource();
			source.Push(AsList(item));
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryClient = new FakeAiClient();
			summaryClient.FileHandler = async (_, cancellationToken) =>
			{
				await release.Task.WaitAsync(cancellationToken);

				return "摘要";
			};
			var session = CreateLiveSession(source, new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();
			await WaitUntilAsync(() => item.TranslatedName is not null, "The item the source held at the start was not translated.");

			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var summary = session.SummarizeFilesAsync(new[] { file });

			// The run owns the session, so the file waits for the summary chain instead of returning at once.
			Assert.IsFalse(summary.IsCompleted);

			release.TrySetResult();
			await summary.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, summaryClient.Files.Count);
			Assert.AreEqual("摘要", file.AiSummary);
			Assert.IsNull(file.AiSummaryError);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));
		}

		[TestMethod]
		public async Task SummarizeFilesAsync_WithLiveSource_EndsWhenTheSessionStops()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var source = new FakeItemSource();
			source.Push(AsList(item));
			var summaryClient = new FakeAiClient();
			var session = CreateLiveSession(source, new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();
			await WaitUntilAsync(() => item.TranslatedName is not null, "The item the source held at the start was not translated.");

			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var summary = session.SummarizeFilesAsync(new[] { file });

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));
			await summary.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsTrue(summary.IsCompletedSuccessfully);
			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task QueuesSummaries_WhileALiveSessionTranslates_IsTrue()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var source = new FakeItemSource();
			source.Push(AsList(item));
			var session = CreateLiveSession(source, new FakeAiClient(), null, new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();

			// The run holds the translation chain from the start, so a summary would wait for it.
			Assert.IsTrue(session.IsRunning);
			Assert.IsTrue(session.QueuesSummaries);

			await WaitUntilAsync(() => item.TranslatedName is not null, "The item the source held at the start was not translated.");

			// The chains of a session that follows a source keep running after the last request.
			Assert.IsTrue(session.QueuesSummaries);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.QueuesSummaries);
		}

		[TestMethod]
		public async Task QueuesSummaries_WhileALiveSessionOnlySummarizes_IsFalse()
		{
			var source = new FakeItemSource();
			source.Push(AsList(CreateFile(@"C:\items\a.txt", "a.txt")));
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryClient = new FakeAiClient();
			summaryClient.FileHandler = async (_, cancellationToken) =>
			{
				await release.Task.WaitAsync(cancellationToken);

				return "摘要";
			};
			var session = CreateLiveSession(source, new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), () => true);

			var file = CreateFile(@"C:\items\notes.txt", "notes.txt");
			var summary = session.SummarizeFilesAsync(new[] { file });

			// No translation chain runs, so a summary started now would not be queued: it would be dropped.
			Assert.IsTrue(session.IsRunning);
			Assert.IsFalse(session.QueuesSummaries);

			release.TrySetResult();
			await summary.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual("摘要", file.AiSummary);
		}

		[TestMethod]
		public async Task QueuesSummaries_ForASessionOfAFixedList_IsFalse()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var client = new FakeAiClient();

			// The request stays in flight until the test lets it go
			async IAsyncEnumerable<AiStreamItem> Handler(IReadOnlyList<string> names, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				await release.Task.WaitAsync(cancellationToken);

				await foreach (var reply in Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken))
					yield return reply;
			}

			client.Handler = Handler;
			var session = new AiTranslationSession(AsList(item), client, null, new FakeAiTranslationCache(), Language, () => true);

			var run = session.StartAsync();

			// A session of a fixed list ends with its run, so no chain would take a summary in.
			Assert.IsTrue(session.IsRunning);
			Assert.IsFalse(session.QueuesSummaries);

			release.TrySetResult();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual("t0", item.TranslatedName);
			Assert.IsFalse(session.QueuesSummaries);
		}

		// A summary of files that starts in the details view keeps a session of a fixed list, which translates nothing
		[TestMethod]
		public async Task IsTranslating_WhileASessionOnlySummarizes_IsFalse()
		{
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryClient = new FakeAiClient();
			summaryClient.FileHandler = async (_, cancellationToken) =>
			{
				await release.Task.WaitAsync(cancellationToken);

				return "摘要";
			};
			var session = new AiTranslationSession([], new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), Language, () => true);

			var summary = session.SummarizeFilesAsync(new[] { CreateFile(@"C:\items\notes.txt", "notes.txt") });

			// The summary keeps the session, but the session translates nothing
			Assert.IsTrue(session.IsRunning);
			Assert.IsFalse(session.IsTranslating);

			release.TrySetResult();
			await summary.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.IsRunning);
		}

		[TestMethod]
		public async Task IsTranslating_WhileASessionTranslates_IsTrueUntilItStops()
		{
			var source = new FakeItemSource();
			source.Push(AsList(CreateFile(@"C:\items\a.txt", "a.txt")));
			var session = CreateLiveSession(source, new FakeAiClient(), new FakeAiClient(), new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();

			Assert.IsTrue(session.IsTranslating);

			session.Stop();
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.IsTranslating);
		}

		// The stop cancels the requests, but a chain leaves its request only once it returns. Until then the session runs on.
		[TestMethod]
		public async Task QueuesSummaries_AfterStop_IsFalseWhileAChainIsStillInARequest()
		{
			var item = CreateFile(@"C:\items\a.txt", "a.txt");
			var source = new FakeItemSource();
			source.Push(AsList(item));
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var summaryClient = new FakeAiClient();

			// The request in flight pays no attention to the cancellation
			summaryClient.FileHandler = async (_, _) =>
			{
				await release.Task;

				return "摘要";
			};
			var session = CreateLiveSession(source, new FakeAiClient(), summaryClient, new FakeAiTranslationCache(), () => true);

			var run = session.StartAsync();
			await WaitUntilAsync(() => item.TranslatedName is not null, "The item the source held at the start was not translated.");

			var summary = session.SummarizeFilesAsync(new[] { CreateFile(@"C:\items\notes.txt", "notes.txt") });
			await WaitUntilAsync(() => summaryClient.Files.Count == 1, "The summary chain did not take the file in.");

			session.Stop();

			// The summary chain is still in its request, so the session runs on, but it takes in no file anymore
			Assert.IsTrue(session.IsRunning);
			Assert.IsFalse(session.QueuesSummaries);

			var late = session.SummarizeFilesAsync(new[] { CreateFile(@"C:\items\late.txt", "late.txt") });

			Assert.IsTrue(late.IsCompletedSuccessfully);

			release.TrySetResult();
			await summary.WaitAsync(TimeSpan.FromSeconds(10));
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(1, summaryClient.Files.Count);
		}

		// A chain that throws ends the session, so that the other chain stops waiting for the source
		[TestMethod]
		public async Task StartAsync_WithLiveSource_EndsWhenAChainThrows()
		{
			var first = CreateFile(@"C:\items\a.txt", "a.txt");
			var second = CreateFile(@"C:\items\b.txt", "b.txt");
			var source = new FakeItemSource();
			source.Push(AsList(first));
			var session = CreateLiveSession(source, new FakeAiClient(), new FakeAiClient(), new FakeAiTranslationCache(), () => true);

			// Only the translation chain reports the count of the source, and its report fails once a second item is drawn
			bool fail = false;
			session.ProgressChanged += (_, _) =>
			{
				if (fail)
					throw new InvalidOperationException("The progress could not be reported.");
			};

			var run = session.StartAsync();
			await WaitUntilAsync(() => first.TranslatedName is not null, "The item the source held at the start was not translated.");

			fail = true;
			source.Push(AsList(first, second));

			// The summary chain waits for the source with nothing to do, so the run ends only because the failed chain stopped the session
			await run.WaitAsync(TimeSpan.FromSeconds(10));

			Assert.IsFalse(session.IsRunning);
			Assert.IsNull(second.TranslatedName);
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

		// Waits for a value that another thread writes, so that the assertions never run before it.
		private static async Task WaitUntilAsync(Func<bool> condition, string message)
		{
			for (int attempt = 0; attempt < 1000 && !condition(); attempt++)
				await Task.Delay(10);

			Assert.IsTrue(condition(), message);
		}

		// The service hands the changes of a source to the session it built, so a test that builds the session itself does the same.
		private static AiTranslationSession CreateLiveSession(FakeItemSource source, IAiClient translationClient, IAiClient? summaryClient, IAiTranslationCache cache, Func<bool> isCurrent)
		{
			var session = new AiTranslationSession(source.GetItems(), translationClient, summaryClient, cache, Language, isCurrent, source);

			source.ItemsChanged += (_, _) => session.SourceChanged();

			return session;
		}

		// The fake takes its items in the type of its interface, so the array becomes that list here, where CsWinRT does not report it.
		private static IReadOnlyList<ListedItem> AsList(params ListedItem[] items)
			=> items;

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

		// The whole reply of one request, as the items a stream hands out one by one.
		private static async IAsyncEnumerable<AiStreamItem> Items(IEnumerable<string?> texts, [EnumeratorCancellation] CancellationToken cancellationToken)
		{
			int index = 0;

			foreach (var text in texts)
			{
				cancellationToken.ThrowIfCancellationRequested();

				yield return new AiStreamItem(index++, text ?? string.Empty);
			}
		}

		private static async IAsyncEnumerable<AiStreamItem> ItemsThenThrow(IEnumerable<string?> texts, Exception failure, [EnumeratorCancellation] CancellationToken cancellationToken)
		{
			await foreach (var item in Items(texts, cancellationToken))
				yield return item;

			throw failure;
		}

		private sealed class FakeItemSource : IAiItemSource
		{
			public IReadOnlyList<ListedItem> Items = [];

			public event EventHandler? ItemsChanged;

			public IReadOnlyList<ListedItem> GetItems() => Items;

			public void Push(IReadOnlyList<ListedItem> items)
			{
				Items = items;
				ItemsChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		private sealed class FakeAiClient : IAiClient
		{
			public List<IReadOnlyList<string>> Batches { get; } = [];

			public List<IReadOnlyList<AiFolderDescriptor>> FolderBatches { get; } = [];

			public List<AiFileDescriptor> Files { get; } = [];

			public List<string> Languages { get; } = [];

			public int MaxBatchSize { get; set; } = 20;

			/// <summary>
			/// Runs when a request starts, before the handler.
			/// </summary>
			public Action? OnCall { get; set; }

			public Func<IReadOnlyList<string>, CancellationToken, IAsyncEnumerable<AiStreamItem>> Handler { get; set; }
				= (names, cancellationToken) => Items(names.Select((_, index) => (string?)$"t{index}"), cancellationToken);

			public Func<IReadOnlyList<AiFolderDescriptor>, CancellationToken, IAsyncEnumerable<AiStreamItem>> FolderHandler { get; set; }
				= (folders, cancellationToken) => Items(folders.Select((_, index) => (string?)$"s{index}"), cancellationToken);

			public Func<AiFileDescriptor, CancellationToken, Task<string>> FileHandler { get; set; }
				= (_, _) => Task.FromResult("s0");

			public async IAsyncEnumerable<AiStreamItem> TranslateNamesStreamingAsync(IReadOnlyList<string> names, string targetLanguage, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				Batches.Add(names);
				Languages.Add(targetLanguage);
				OnCall?.Invoke();

				await foreach (var item in Handler(names, cancellationToken))
					yield return item;
			}

			public async IAsyncEnumerable<AiStreamItem> SummarizeFoldersStreamingAsync(IReadOnlyList<AiFolderDescriptor> folders, string targetLanguage, [EnumeratorCancellation] CancellationToken cancellationToken)
			{
				FolderBatches.Add(folders);
				Languages.Add(targetLanguage);
				OnCall?.Invoke();

				await foreach (var item in FolderHandler(folders, cancellationToken))
					yield return item;
			}

			public async Task<IReadOnlyList<string?>> TranslateNamesAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken)
			{
				var translations = new List<string?>();

				await foreach (var item in TranslateNamesStreamingAsync(names, targetLanguage, cancellationToken))
					translations.Add(item.Text);

				return translations;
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

			public List<string> Written { get; } = [];

			public int SaveCount { get; private set; }

			public int Count => _entries.Count;

			public string? Get(string key)
				=> _entries.TryGetValue(key, out var value) ? value : null;

			public void Set(string key, string value)
			{
				_entries[key] = value;
				Written.Add(value);
			}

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
