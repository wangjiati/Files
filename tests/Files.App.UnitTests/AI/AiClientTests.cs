// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Contracts;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.ComponentModel;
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
		private const string OpenAiResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"t\":\"文档\",\"s\":\"说明\"}]"}}]}""";
		private const string AnthropicResponse = """{"content":[{"type":"tool_use","id":"tool_1"},{"type":"text","text":"[{\"i\":0,\"t\":\"文档\",\"s\":\"说明\"}]"}]}""";
		private const string OpenAiUnparsableResponse = """{"choices":[{"message":{"role":"assistant","content":"没有 JSON"}}]}""";

		private static readonly AiPromptItem[] FileItems = [new AiPromptItem("a.txt", "1 KB", null, null)];

		[TestMethod]
		public async Task CompleteAsync_OpenAi_PostsToChatCompletionsWithBearer()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));
			var client = CreateClient(handler, new FakeSettings { TranslationEndpointUrl = "https://api.openai.com/v1", TranslationModelName = "gpt-4o-mini" }, new FakeKeyStore("k"));

			await client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.openai.com/v1/chat/completions", handler.LastRequestUri!.ToString());
			Assert.AreEqual("Bearer k", handler.LastAuthorization);

			using var body = JsonDocument.Parse(handler.LastBody);
			Assert.AreEqual("gpt-4o-mini", body.RootElement.GetProperty("model").GetString());
			Assert.AreEqual(2, body.RootElement.GetProperty("messages").GetArrayLength());
			Assert.AreEqual(0d, body.RootElement.GetProperty("temperature").GetDouble());
		}

		[TestMethod]
		public async Task CompleteAsync_BaseUrlWithTrailingSlashOrFullPath_IsNotDoubled()
		{
			var trailingSlash = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));
			await CreateClient(trailingSlash, new FakeSettings { TranslationEndpointUrl = "https://api.openai.com/v1/" })
				.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.openai.com/v1/chat/completions", trailingSlash.LastRequestUri!.ToString());

			var fullPath = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));
			await CreateClient(fullPath, new FakeSettings { TranslationEndpointUrl = "https://api.openai.com/v1/chat/completions" })
				.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.openai.com/v1/chat/completions", fullPath.LastRequestUri!.ToString());

			var anthropicFullPath = new StubHandler(Json(HttpStatusCode.OK, AnthropicResponse));
			await CreateClient(anthropicFullPath, new FakeSettings { TranslationPresetId = "anthropic-messages", TranslationEndpointUrl = "https://api.anthropic.com/v1/messages/" })
				.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", anthropicFullPath.LastRequestUri!.ToString());
		}

		[TestMethod]
		public async Task CompleteAsync_EmptyKey_OmitsAuthorizationHeader()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));
			var client = CreateClient(handler, new FakeSettings(), new FakeKeyStore(string.Empty));

			await client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.IsNull(handler.LastAuthorization);
		}

		[TestMethod]
		public async Task CompleteAsync_Anthropic_SendsApiKeyAndVersionHeaders()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicResponse));
			var client = CreateClient(handler, new FakeSettings { TranslationPresetId = "anthropic-messages", TranslationEndpointUrl = "https://api.anthropic.com", TranslationModelName = "claude-3-5-haiku-latest" }, new FakeKeyStore("k"));

			await client.CompleteAsync(AiPromptKind.TranslateAndSummarizeFolders, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", handler.LastRequestUri!.ToString());
			Assert.AreEqual("k", handler.LastApiKeyHeader);
			Assert.AreEqual("2023-06-01", handler.LastAnthropicVersion);
			Assert.IsNull(handler.LastAuthorization);

			using var body = JsonDocument.Parse(handler.LastBody);
			StringAssert.Contains(body.RootElement.GetProperty("system").GetString()!, "You translate file and folder names into English (United States).");

			var messages = body.RootElement.GetProperty("messages");
			Assert.AreEqual(1, messages.GetArrayLength());
			Assert.AreEqual("user", messages[0].GetProperty("role").GetString());
		}

		[TestMethod]
		public async Task CompleteAsync_FolderPayload_CapsChildrenAtFifty()
		{
			string[] children = Enumerable.Range(0, 60).Select(i => $"child{i}").ToArray();
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));

			await CreateClient(handler).CompleteAsync(AiPromptKind.TranslateAndSummarizeFolders, [new AiPromptItem("folder", null, children, null)], CancellationToken.None);

			using var payload = ParseUserPayload(handler);
			var item = payload.RootElement[0];
			Assert.AreEqual(50, item.GetProperty("children").GetArrayLength());
			Assert.AreEqual("child0", item.GetProperty("children")[0].GetString());
			Assert.AreEqual("child49", item.GetProperty("children")[49].GetString());
		}

		[TestMethod]
		public async Task CompleteAsync_FilePayload_OmitsChildrenAndHeadWhenNull()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));

			await CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			using var payload = ParseUserPayload(handler);
			var item = payload.RootElement[0];
			Assert.AreEqual("a.txt", item.GetProperty("name").GetString());
			Assert.AreEqual("1 KB", item.GetProperty("size").GetString());
			Assert.IsFalse(item.TryGetProperty("children", out _));
			Assert.IsFalse(item.TryGetProperty("head", out _));
		}

		[TestMethod]
		public async Task CompleteAsync_ReadsOpenAiChoicesMessageContent()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiResponse));

			var items = await CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual(1, items.Count);
			Assert.AreEqual("文档", items[0]!.Translation);
			Assert.AreEqual("说明", items[0]!.Summary);
		}

		[TestMethod]
		public async Task CompleteAsync_ReadsAnthropicTextBlock()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicResponse));
			var client = CreateClient(handler, new FakeSettings { TranslationPresetId = "anthropic-messages", TranslationEndpointUrl = "https://api.anthropic.com" });

			var items = await client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual(1, items.Count);
			Assert.AreEqual("文档", items[0]!.Translation);
			Assert.AreEqual("说明", items[0]!.Summary);
		}

		[TestMethod]
		public async Task CompleteAsync_ServerError_RetriesOnceThenThrows()
		{
			var recovering = new StubHandler(Json(HttpStatusCode.InternalServerError, string.Empty), Json(HttpStatusCode.OK, OpenAiResponse));

			var items = await CreateClient(recovering).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual(2, recovering.Requests);
			Assert.AreEqual("文档", items[0]!.Translation);

			var failing = new StubHandler(Json(HttpStatusCode.InternalServerError, string.Empty), Json(HttpStatusCode.InternalServerError, string.Empty));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(failing).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(2, failing.Requests);
			StringAssert.Contains(error.Message, "500");
		}

		[TestMethod]
		public async Task CompleteAsync_BadRequest_DoesNotRetry()
		{
			var handler = new StubHandler(Json(HttpStatusCode.BadRequest, "{}"));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(1, handler.Requests);
			StringAssert.Contains(error.Message, "400");
		}

		[TestMethod]
		public async Task CompleteAsync_Cancelled_DoesNotRetry()
		{
			using var cancellation = new CancellationTokenSource();
			var handler = new StubHandler(() =>
			{
				cancellation.Cancel();
				throw new TaskCanceledException("cancelled");
			});

			try
			{
				await CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, cancellation.Token);
				Assert.Fail("A cancelled request must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task CompleteAsync_UnparsableReply_Throws()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, OpenAiUnparsableResponse));

			await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task CompleteAsync_NotConfigured_Throws()
		{
			var handler = new StubHandler();
			var client = CreateClient(handler, new FakeSettings { TranslationEndpointUrl = string.Empty });

			await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(0, handler.Requests);
		}

		[TestMethod]
		public async Task CompleteAsync_Anthropic_BaseEndingWithV1_AppendsOnlyMessages()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, AnthropicResponse));
			var client = CreateClient(handler, new FakeSettings { TranslationPresetId = "anthropic-messages", TranslationEndpointUrl = "https://api.anthropic.com/v1" });

			await client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None);

			Assert.AreEqual("https://api.anthropic.com/v1/messages", handler.LastRequestUri!.ToString());
		}

		[TestMethod]
		[DataRow("http://")]
		[DataRow("api.openai.com/v1")]
		public async Task CompleteAsync_InvalidEndpointUrl_ThrowsAiClientException(string endpointUrl)
		{
			var handler = new StubHandler();
			var client = CreateClient(handler, new FakeSettings { TranslationEndpointUrl = endpointUrl });

			await Assert.ThrowsExactlyAsync<AiClientException>(
				() => client.CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(0, handler.Requests);
		}

		[TestMethod]
		public async Task CompleteAsync_NonObjectJsonRoot_ThrowsAiClientException()
		{
			var handler = new StubHandler(Json(HttpStatusCode.OK, "[]"));

			await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task CompleteAsync_NonSuccess_IncludesRequestUriAndTruncatedBody()
		{
			string head = new string('h', 512);
			var handler = new StubHandler(Json(HttpStatusCode.BadRequest, head + "TAIL"));

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			StringAssert.Contains(error.Message, "https://api.openai.com/v1/chat/completions");
			StringAssert.Contains(error.Message, head);
			Assert.IsFalse(error.Message.Contains("TAIL", StringComparison.Ordinal));
		}

		[TestMethod]
		public void CreateSharedHandler_DoesNotFollowRedirects()
		{
			// Following a redirect could send the API key header to another host.
			using var handler = (HttpClientHandler)AiClient.CreateSharedHandler();

			Assert.IsFalse(handler.AllowAutoRedirect);
		}

		[TestMethod]
		public async Task CompleteAsync_Redirect_IsReportedAsStatusCode()
		{
			var handler = new StubHandler(() =>
			{
				var response = new HttpResponseMessage(HttpStatusCode.Found);
				response.Headers.Location = new Uri("https://example.invalid/chat/completions");
				return response;
			});

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				() => CreateClient(handler).CompleteAsync(AiPromptKind.SummarizeFiles, FileItems, CancellationToken.None));

			Assert.AreEqual(1, handler.Requests);
			StringAssert.Contains(error.Message, "302");
		}

		private static AiClient CreateClient(StubHandler handler, FakeSettings? settings = null, FakeKeyStore? keyStore = null)
		{
			settings ??= new FakeSettings();
			keyStore ??= new FakeKeyStore("k");

			return new AiClient(settings, new AiServiceResolver(settings, keyStore), new HttpClient(handler));
		}

		private static Func<HttpResponseMessage> Json(HttpStatusCode statusCode, string body)
			=> () => new HttpResponseMessage(statusCode) { Content = new StringContent(body) };

		private static JsonDocument ParseUserPayload(StubHandler handler)
		{
			using var body = JsonDocument.Parse(handler.LastBody);
			string content = body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;

			return JsonDocument.Parse(content);
		}

		private sealed class StubHandler : HttpMessageHandler
		{
			private readonly Queue<Func<HttpResponseMessage>> _responses = new();

			public StubHandler(params Func<HttpResponseMessage>[] responses)
			{
				foreach (var response in responses)
					_responses.Enqueue(response);
			}

			public int Requests { get; private set; }

			public Uri? LastRequestUri { get; private set; }

			public string? LastAuthorization { get; private set; }

			public string? LastApiKeyHeader { get; private set; }

			public string? LastAnthropicVersion { get; private set; }

			public string LastBody { get; private set; } = string.Empty;

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				Requests++;
				LastRequestUri = request.RequestUri;
				LastAuthorization = request.Headers.Authorization?.ToString();
				LastApiKeyHeader = GetHeader(request, "x-api-key");
				LastAnthropicVersion = GetHeader(request, "anthropic-version");
				LastBody = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();

				if (_responses.Count is 0)
					throw new InvalidOperationException("The stub handler received an unexpected request.");

				return _responses.Dequeue()();
			}

			private static string? GetHeader(HttpRequestMessage request, string name)
				=> request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
		}

		private sealed class FakeSettings : IAiSettingsService
		{
			public event PropertyChangedEventHandler? PropertyChanged;

			public string TranslationPresetId { get; set; } = "openai-chat";

			public bool TranslationUsesBuiltInService { get; set; } = true;

			public bool TranslationUsesSummaryService { get; set; }

			public string TranslationEndpointUrl { get; set; } = "https://api.openai.com/v1";

			public string TranslationModelName { get; set; } = "gpt-4o-mini";

			public string SummaryPresetId { get; set; } = "openai-chat";

			public bool SummaryUsesBuiltInService { get; set; } = true;

			public bool SummaryUsesTranslationService { get; set; }

			public string SummaryEndpointUrl { get; set; } = string.Empty;

			public string SummaryModelName { get; set; } = string.Empty;

			public string TargetLanguage { get; set; } = "en-US";

			public string ResolveTargetLanguage() => string.IsNullOrWhiteSpace(TargetLanguage) ? "en-US" : TargetLanguage;
		}

		private sealed class FakeKeyStore(string apiKey) : IAiApiKeyStore
		{
			public bool IsPersisted(AiServiceSlot slot) => true;

			public string GetApiKey(AiServiceSlot slot) => apiKey;

			public void SetApiKey(AiServiceSlot slot, string key) => apiKey = key;
		}
	}
}
