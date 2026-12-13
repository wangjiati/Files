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
		private const string FileSummaryReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"s\":\"会议纪要\"}]"}}]}""";
		private const string EmptyFileSummaryReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"s\":\"\"}]"}}]}""";
		private const string MissingFileSummaryReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[]"}}]}""";
		private const string TranslationReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"t\":\"文档\"}]"}}]}""";
		private const string IndexedTranslationReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"t\":\"文档\"},{\"i\":2,\"t\":\"源码\"}]"}}]}""";
		private const string AnthropicTranslationReplyResponse = """{"content":[{"type":"tool_use","id":"tool_1"},{"type":"text","text":"[{\"i\":0,\"t\":\"文档\"}]"}]}""";

		private static readonly AiServicePreset DelimitedPreset = AiServicePresets.Get("tencent-hy-mt");
		private static readonly AiServicePreset JsonPreset = AiServicePresets.Get("tencent-hy4-flash");
		private static readonly AiServicePreset PlainPreset = AiServicePresets.Get("openai-chat");
		private static readonly AiServicePreset AnthropicPreset = AiServicePresets.Get("anthropic-messages");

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
		public async Task TranslateNamesAsync_JsonPreset_SendsJsonPromptAndParsesIndex()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, IndexedTranslationReplyResponse));
			var client = CreateClient(handler, PlainPreset);

			var translations = await client.TranslateNamesAsync(["a.txt", "b.txt", "c.txt"], Language, CancellationToken.None);

			CollectionAssert.AreEqual(new string?[] { "文档", null, "源码" }, translations.ToArray());

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			var messages = body.RootElement.GetProperty("messages");
			string languageName = AiLanguage.ToLanguageName(Language, PlainPreset.LanguageStyle);

			Assert.AreEqual(
				$"You translate file and folder names into {languageName}. Reply with JSON only: an array of objects `{{\"i\": <index>, \"t\": <translated name>}}`, one per input item, in the same order. Keep the file extension and separators such as ., _ and - unchanged. If a name is already in {languageName}, or is a technical identifier that should not be translated (for example .gitignore, LICENSE, package.json), return it unchanged. Do not add explanations.",
				messages[0].GetProperty("content").GetString());
			StringAssert.Contains(messages[1].GetProperty("content").GetString()!, "\"name\":\"a.txt\"");
		}

		[TestMethod]
		public async Task TranslateNamesAsync_TuningRejected400_RetriesWithoutTuning()
		{
			var handler = new StubHandler(Json(HttpStatusCode.BadRequest, "{}"), Json(HttpStatusCode.OK, TranslationReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			var translations = await client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual(2, handler.Requests);
			Assert.AreEqual("文档", translations[0]);

			using var rejected = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsTrue(rejected.RootElement.TryGetProperty("thinking", out _));

			using var retried = JsonDocument.Parse(handler.Bodies[1]);
			Assert.IsFalse(retried.RootElement.TryGetProperty("thinking", out _));
		}

		[TestMethod]
		public async Task TranslateNamesAsync_TuningRejected400_KeepsRetryBudgetAfterFallback()
		{
			var handler = new StubHandler(
				Json(HttpStatusCode.BadRequest, "{}"),
				Json(HttpStatusCode.InternalServerError, string.Empty),
				Json(HttpStatusCode.OK, TranslationReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			var translations = await client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual(3, handler.Requests);
			Assert.AreEqual("文档", translations[0]);

			using var retried = JsonDocument.Parse(handler.Bodies[2]);
			Assert.IsFalse(retried.RootElement.TryGetProperty("thinking", out _));
		}

		[TestMethod]
		public async Task SummarizeFileAsync_TextFile_SendsNameSizeAndHeadAndParsesSummary()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, FileSummaryReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			string summary = await client.SummarizeFileAsync(new AiFileDescriptor("notes.txt", "12 KB", "first lines"), Language, CancellationToken.None);

			Assert.AreEqual("会议纪要", summary);
			Assert.AreEqual(1, handler.Requests);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			var messages = body.RootElement.GetProperty("messages");
			string system = messages[0].GetProperty("content").GetString()!;

			StringAssert.Contains(system, "You describe what a file is");
			StringAssert.Contains(system, AiLanguage.ToLanguageName(Language, JsonPreset.LanguageStyle));

			using var user = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
			var item = user.RootElement[0];

			Assert.AreEqual("notes.txt", item.GetProperty("name").GetString());
			Assert.AreEqual("12 KB", item.GetProperty("size").GetString());
			Assert.AreEqual("first lines", item.GetProperty("head").GetString());
		}

		[TestMethod]
		[DataRow(EmptyFileSummaryReplyResponse)]
		[DataRow(MissingFileSummaryReplyResponse)]
		public async Task SummarizeFileAsync_EmptySummary_ReturnsEmptyString(string reply)
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, reply));
			var client = CreateClient(handler, JsonPreset);

			string summary = await client.SummarizeFileAsync(new AiFileDescriptor("notes.txt", "12 KB", null), Language, CancellationToken.None);

			Assert.AreEqual(string.Empty, summary);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task SummarizeFileAsync_FileWithoutHead_OmitsHead()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, FileSummaryReplyResponse));
			var client = CreateClient(handler, JsonPreset);

			await client.SummarizeFileAsync(new AiFileDescriptor("photo.jpg", "2 MB", null), Language, CancellationToken.None);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			using var user = JsonDocument.Parse(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);

			Assert.IsFalse(user.RootElement[0].TryGetProperty("head", out _));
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

		[TestMethod]
		public async Task Complete_ServerError_RetriesOnceThenThrows()
		{
			var recovering = new StubHandler(
				Json(HttpStatusCode.InternalServerError, string.Empty),
				Json(HttpStatusCode.OK, TranslationReplyResponse));

			var translations = await CreateClient(recovering, PlainPreset).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual(2, recovering.Requests);
			Assert.AreEqual("文档", translations[0]);

			var failing = new StubHandler(
				Json(HttpStatusCode.InternalServerError, string.Empty),
				Json(HttpStatusCode.InternalServerError, string.Empty));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(failing, PlainPreset).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(2, failing.Requests);
			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
		}

		[TestMethod]
		public async Task Complete_TransportFailure_RetriesOnceThenThrows()
		{
			var recovering = new StubHandler(
				() => throw new HttpRequestException("connection reset"),
				Json(HttpStatusCode.OK, TranslationReplyResponse));

			var translations = await CreateClient(recovering, PlainPreset).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual(2, recovering.Requests);
			Assert.AreEqual("文档", translations[0]);

			var failing = new StubHandler(
				() => throw new HttpRequestException("connection reset"),
				() => throw new HttpRequestException("connection reset"));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(failing, PlainPreset).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(2, failing.Requests);
			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
		}

		[TestMethod]
		public async Task Complete_Timeout_RetriesOnceThenThrows()
		{
			var handler = new StubHandler(
				() => throw new TaskCanceledException("timed out"),
				() => throw new TaskCanceledException("timed out"));
			var client = CreateClient(handler, PlainPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(2, handler.Requests);
			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
		}

		[TestMethod]
		public async Task Complete_BaseUrlWithTrailingSlashOrFullPath_IsNotDoubled()
		{
			var trailingSlash = new StubHandler(Json(HttpStatusCode.OK, TranslationReplyResponse));
			await CreateClient(trailingSlash, PlainPreset, endpointUrl: "https://api.openai.com/v1/")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual("https://api.openai.com/v1/chat/completions", trailingSlash.LastRequestUri!.ToString());

			var fullPath = new StubHandler(Json(HttpStatusCode.OK, TranslationReplyResponse));
			await CreateClient(fullPath, PlainPreset, endpointUrl: "https://api.openai.com/v1/chat/completions")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual("https://api.openai.com/v1/chat/completions", fullPath.LastRequestUri!.ToString());

			var anthropicFullPath = new StubHandler(Json(HttpStatusCode.OK, AnthropicTranslationReplyResponse));
			await CreateClient(anthropicFullPath, AnthropicPreset, endpointUrl: "https://api.anthropic.com/v1/messages/")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", anthropicFullPath.LastRequestUri!.ToString());
		}

		[TestMethod]
		public async Task Complete_Anthropic_BaseEndingWithV1_AppendsOnlyMessages()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicTranslationReplyResponse));
			await CreateClient(handler, AnthropicPreset, endpointUrl: "https://api.anthropic.com/v1")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", handler.LastRequestUri!.ToString());
		}

		[TestMethod]
		public async Task Complete_EmptyKey_OmitsAuthorizationHeader()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, TranslationReplyResponse));
			await CreateClient(handler, PlainPreset, apiKey: string.Empty)
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.IsNull(handler.LastAuthorization);
		}

		[TestMethod]
		public async Task Complete_Anthropic_SendsApiKeyAndVersionHeaders()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicTranslationReplyResponse));
			await CreateClient(handler, AnthropicPreset, endpointUrl: "https://api.anthropic.com", modelName: "claude-3-5-haiku-latest")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", handler.LastRequestUri!.ToString());
			Assert.AreEqual("k", handler.LastApiKeyHeader);
			Assert.AreEqual("2023-06-01", handler.LastAnthropicVersion);
			Assert.IsNull(handler.LastAuthorization);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.AreEqual("claude-3-5-haiku-latest", body.RootElement.GetProperty("model").GetString());
			Assert.IsFalse(body.RootElement.GetProperty("stream").GetBoolean());
			Assert.IsFalse(body.RootElement.TryGetProperty("thinking", out _));
			StringAssert.Contains(body.RootElement.GetProperty("system").GetString()!, "You translate file and folder names into");

			var messages = body.RootElement.GetProperty("messages");
			Assert.AreEqual(1, messages.GetArrayLength());
			Assert.AreEqual("user", messages[0].GetProperty("role").GetString());
		}

		[TestMethod]
		public async Task Complete_Anthropic_DisableThinking_SendsThinkingDisabled()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicTranslationReplyResponse));
			var preset = AnthropicPreset with { Tuning = new AiRequestTuning(DisableThinking: true) };
			await CreateClient(handler, preset, endpointUrl: "https://api.anthropic.com")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.AreEqual("disabled", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
		}

		[TestMethod]
		public async Task Complete_Anthropic_ReadsTextBlock()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicTranslationReplyResponse));

			var translations = await CreateClient(handler, AnthropicPreset, endpointUrl: "https://api.anthropic.com")
				.TranslateNamesAsync(["a.txt"], Language, CancellationToken.None);

			Assert.AreEqual(1, translations.Count);
			Assert.AreEqual("文档", translations[0]);
		}

		[TestMethod]
		public async Task Complete_NonObjectJsonRoot_Throws()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, "[]"));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler, PlainPreset).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		[DataRow("http://")]
		[DataRow("api.openai.com/v1")]
		public async Task Complete_InvalidEndpointUrl_ThrowsNotAvailable(string endpointUrl)
		{
			var handler = new StubHandler();

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler, PlainPreset, endpointUrl: endpointUrl).TranslateNamesAsync(["a.txt"], Language, CancellationToken.None));

			Assert.AreEqual(AiFailureKind.NotAvailable, error.Kind);
			Assert.AreEqual(0, handler.Requests);
		}

		[TestMethod]
		public void CreateSharedHandler_DoesNotFollowRedirects()
		{
			// Following a redirect could send the API key header to another host.
			using var handler = (HttpClientHandler)AiClient.CreateSharedHandler();

			Assert.IsFalse(handler.AllowAutoRedirect);
		}

		private static AiClient CreateClient(
			StubHandler handler,
			AiServicePreset preset,
			bool isExpired = false,
			string endpointUrl = "https://api.example.com/v1",
			string modelName = "model",
			string apiKey = "k")
			=> new(
				new AiServiceConfig(preset, endpointUrl, modelName, apiKey, IsBuiltIn: false, IsExpired: isExpired),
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

			public Uri? LastRequestUri { get; private set; }

			public string? LastAuthorization { get; private set; }

			public string? LastApiKeyHeader { get; private set; }

			public string? LastAnthropicVersion { get; private set; }

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				Requests++;
				LastRequestUri = request.RequestUri;
				LastAuthorization = request.Headers.Authorization?.ToString();
				LastApiKeyHeader = GetHeader(request, "x-api-key");
				LastAnthropicVersion = GetHeader(request, "anthropic-version");
				Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync());

				if (_responses.Count is 0)
					throw new InvalidOperationException("The stub handler received an unexpected request.");

				return _responses.Dequeue()();
			}

			private static string? GetHeader(HttpRequestMessage request, string name)
				=> request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
		}
	}
}
