// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Contracts;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiClientTests
	{
		private const string Language = "zh-CN";
		private const string DelimitedReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"文档<SEP>设计书"}}]}""";
		private const string PaddedDelimitedReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"  文档 <SEP> 设计书 <SEP>"}}]}""";
		private const string SummaryReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"s\":\"项目文档\"},{\"i\":2,\"s\":\"依赖包\"}]"}}]}""";

		private static readonly AiServicePreset DelimitedPreset = AiServicePresets.Get("tencent-hy-mt");
		private static readonly AiServicePreset JsonPreset = AiServicePresets.Get("tencent-hy4-flash");
		private static readonly AiServicePreset PlainPreset = AiServicePresets.Get("openai-chat");

		private static readonly AiFolderDescriptor[] Folders =
		[
			new("docs", ["readme.md"]),
			new("src", []),
			new("packages", ["core.dll"]),
		];

		[TestMethod]
		public async Task TranslateNamesAsync_DelimitedPreset_SendsChinesePromptAndSplitsReply()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, DelimitedReplyResponse));
			var client = CreateClient(handler, DelimitedPreset);

			var translations = await client.TranslateNamesAsync(["a.txt", "b.txt"], Language, CancellationToken.None);

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, translations.ToArray());

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsFalse(body.RootElement.GetProperty("stream").GetBoolean());

			var messages = body.RootElement.GetProperty("messages");
			Assert.AreEqual("你是一个专业的翻译助手。", messages[0].GetProperty("content").GetString());

			string user = messages[1].GetProperty("content").GetString()!;
			StringAssert.Contains(user, "请把下面用 `<SEP>` 分隔的每一项翻译成中文。");
			StringAssert.Contains(user, "a.txt<SEP>b.txt");
		}

		[TestMethod]
		public async Task TranslateNamesAsync_DelimitedPreset_CountMismatch_ThrowsReplyMismatch()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, DelimitedReplyResponse));
			var client = CreateClient(handler, DelimitedPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt", "b.txt", "c.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.ReplyMismatch, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task TranslateNamesAsync_DelimitedPreset_TrimsSegmentsAndIgnoresTrailingSeparator()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, PaddedDelimitedReplyResponse));
			var client = CreateClient(handler, DelimitedPreset);

			var translations = await client.TranslateNamesAsync(["a.txt", "b.txt"], Language, CancellationToken.None);

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, translations.ToArray());
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task SummarizeFoldersAsync_JsonPreset_ParsesIndexAndSummary()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, SummaryReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			var summaries = await client.SummarizeFoldersAsync(Folders, Language, CancellationToken.None);

			CollectionAssert.AreEqual(new string?[] { "项目文档", null, "依赖包" }, summaries.ToArray());
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task SummarizeFoldersAsync_DisableThinkingPreset_SendsThinkingDisabled()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, SummaryReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			await client.SummarizeFoldersAsync(Folders, Language, CancellationToken.None);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.AreEqual("disabled", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
		}

		[TestMethod]
		public async Task SummarizeFoldersAsync_TuningRejected400_RetriesWithoutTuning()
		{
			var handler = new StubHandler(Json(HttpStatusCode.BadRequest, "{}"), Json(HttpStatusCode.OK, SummaryReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			var summaries = await client.SummarizeFoldersAsync(Folders, Language, CancellationToken.None);

			Assert.AreEqual(2, handler.Requests);
			Assert.AreEqual("项目文档", summaries[0]);

			using var rejected = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsTrue(rejected.RootElement.TryGetProperty("thinking", out _));

			using var retried = JsonDocument.Parse(handler.Bodies[1]);
			Assert.IsFalse(retried.RootElement.TryGetProperty("thinking", out _));
		}

		[TestMethod]
		[DataRow(HttpStatusCode.Unauthorized)]
		[DataRow(HttpStatusCode.Forbidden)]
		public async Task Complete_Unauthorized_ThrowsUnauthorizedKind(HttpStatusCode statusCode)
		{
			var handler = new StubHandler(Json(statusCode, "{}"));
			var client = CreateClient(handler, PlainPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.Unauthorized, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Complete_RateLimited_RetriesOnceThenThrowsRateLimitedKind()
		{
			var handler = new StubHandler(
				Json(HttpStatusCode.TooManyRequests, "{}"),
				Json(HttpStatusCode.TooManyRequests, "{}"));
			var client = CreateClient(handler, PlainPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.RateLimited, error.Kind);
			Assert.AreEqual(2, handler.Requests);
		}

		[TestMethod]
		public async Task Complete_BadRequest_DoesNotRetry()
		{
			var handler = new StubHandler(Json(HttpStatusCode.BadRequest, "{}"));
			var client = CreateClient(handler, PlainPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Complete_ExpiredConfig_ThrowsBeforeSending()
		{
			var handler = new StubHandler();
			var client = CreateClient(handler, DelimitedPreset, isExpired: true);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.Expired, error.Kind);
			Assert.AreEqual(0, handler.Requests);
		}

		[TestMethod]
		public async Task Complete_Cancelled_DoesNotRetry()
		{
			using var cancellation = new CancellationTokenSource();
			var handler = new StubHandler(() =>
			{
				cancellation.Cancel();
				throw new TaskCanceledException("cancelled");
			});
			var client = CreateClient(handler, PlainPreset);

			try
			{
				await client.TranslateNamesAsync(["a.txt"], Language, cancellation.Token);
				Assert.Fail("A cancelled request must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Complete_NotAvailable_Throws()
		{
			var handler = new StubHandler();
			var client = CreateClient(handler, PlainPreset, endpointUrl: string.Empty);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.NotAvailable, error.Kind);
			Assert.AreEqual(0, handler.Requests);
		}

		private static AiClient CreateClient(
			StubHandler handler,
			AiServicePreset preset,
			bool isExpired = false,
			string endpointUrl = "https://api.example.com/v1",
			string modelName = "model")
			=> new(
				new AiServiceConfig(preset, endpointUrl, modelName, "k", IsBuiltIn: false, IsExpired: isExpired),
				new HttpClient(handler));

		private static Func<HttpResponseMessage> Json(HttpStatusCode statusCode, string body)
			=> () => new HttpResponseMessage(statusCode) { Content = new StringContent(body) };

		private sealed class StubHandler : HttpMessageHandler
		{
			private readonly Queue<Func<HttpResponseMessage>> _responses = new();

			public StubHandler(params Func<HttpResponseMessage>[] responses)
			{
				foreach (var response in responses)
					_responses.Enqueue(response);
			}

			public int Requests { get; private set; }

			public List<string> Bodies { get; } = [];

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				Requests++;
				Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync());

				if (_responses.Count is 0)
					throw new InvalidOperationException("The stub handler received an unexpected request.");

				return _responses.Dequeue()();
			}
		}
	}
}
