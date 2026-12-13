// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Contracts;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiClientStreamingTests
	{
		private const string Language = "zh-CN";
		private const string TranslationReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"[{\"i\":0,\"t\":\"文档\"},{\"i\":2,\"t\":\"源码\"}]"}}]}""";
		private const string DelimitedReplyResponse = """{"choices":[{"message":{"role":"assistant","content":"文档<SEP>设计书"}}]}""";

		private static readonly AiServicePreset DelimitedPreset = AiServicePresets.Get("tencent-hy-mt");
		private static readonly AiServicePreset JsonPreset = AiServicePresets.Get("tencent-hy4-flash");
		private static readonly AiServicePreset PlainPreset = AiServicePresets.Get("openai-chat");

		private static readonly Exception ConnectionReset = new IOException("The connection was reset.");

		private static readonly AiFolderDescriptor[] Folders =
		[
			new("docs", ["readme.md"]),
			new("src", []),
			new("packages", ["core.dll"]),
		];

		[TestMethod]
		public async Task TranslateNamesStreamingAsync_YieldsItemsInOrder()
		{
			// The delimiter reaches the client in pieces, as the built-in service sends it.
			var handler = new StubHandler(() => EventStream(Frame("文档<SE"), Frame("P>设计书"), "data: [DONE]"));
			var client = CreateClient(handler, DelimitedPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 1 }, Indexes(items));
			Assert.AreEqual(1, handler.Requests);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsTrue(body.RootElement.GetProperty("stream").GetBoolean());
			StringAssert.Contains(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!, "a.txt<SEP>b.txt");
		}

		[TestMethod]
		public async Task SummarizeFoldersStreamingAsync_YieldsItemsInOrder()
		{
			string reply = "[{\"i\":0,\"s\":\"项目文档\"},{\"i\":1,\"s\":\"源码\"},{\"i\":2,\"s\":\"依赖包\"}]";
			var handler = new StubHandler(() => EventStream(Frame(reply[..28]), Frame(reply[28..]), "data: [DONE]"));
			var client = CreateClient(handler, JsonPreset);

			var items = await Collect(client.SummarizeFoldersStreamingAsync(Folders, Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "项目文档", "源码", "依赖包" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 1, 2 }, Indexes(items));
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_NonSseResponse_FallsBackToWholeBody()
		{
			var handler = new StubHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(TranslationReplyResponse) });
			var client = CreateClient(handler, JsonPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt", "c.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "源码" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 2 }, Indexes(items));
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_TransportErrorBeforeFirstItem_RetriesOnce()
		{
			var handler = new StubHandler(
				() => throw new HttpRequestException("connection reset"),
				() => EventStream(Frame("文档<SEP>设计书"), "data: [DONE]"));
			var client = CreateClient(handler, DelimitedPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			Assert.AreEqual(2, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_ServerErrorBeforeFirstItem_RetriesOnce()
		{
			var handler = new StubHandler(
				() => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent(string.Empty) },
				() => EventStream(Frame("文档<SEP>设计书"), "data: [DONE]"));
			var client = CreateClient(handler, DelimitedPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			Assert.AreEqual(2, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_TuningRejected400_ResendsWithoutTuningAndStream()
		{
			var handler = new StubHandler(
				() => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{}") },
				() => EventStream(Frame("[{\"i\":0,\"t\":\"文档\"}]"), "data: [DONE]"));
			var client = CreateClient(handler, JsonPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(items));
			Assert.AreEqual(2, handler.Requests);

			using var rejected = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsTrue(rejected.RootElement.TryGetProperty("thinking", out _));
			Assert.IsTrue(rejected.RootElement.GetProperty("stream").GetBoolean());

			using var retried = JsonDocument.Parse(handler.Bodies[1]);
			Assert.IsFalse(retried.RootElement.TryGetProperty("thinking", out _));
			Assert.IsFalse(retried.RootElement.TryGetProperty("stream", out _));
		}

		[TestMethod]
		[DataRow(HttpStatusCode.BadRequest)]
		[DataRow(HttpStatusCode.UnprocessableEntity)]
		public async Task Streaming_StreamRejected400Or422_ResendsWithoutStream(HttpStatusCode statusCode)
		{
			// A service that does not take the stream field answers the second request with the whole reply.
			var handler = new StubHandler(
				() => new HttpResponseMessage(statusCode) { Content = new StringContent("{}") },
				() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(TranslationReplyResponse) });
			var client = CreateClient(handler, PlainPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt", "c.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "源码" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 2 }, Indexes(items));
			Assert.AreEqual(2, handler.Requests);

			using var rejected = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsTrue(rejected.RootElement.GetProperty("stream").GetBoolean());

			using var retried = JsonDocument.Parse(handler.Bodies[1]);
			Assert.IsFalse(retried.RootElement.TryGetProperty("stream", out _));
		}

		[TestMethod]
		public async Task Streaming_Redirect_IsReportedAsFailureWithoutSendingAgain()
		{
			// The shared handler does not follow redirects, so that the API key header cannot reach the host of the Location header.
			var handler = new StubHandler(() =>
			{
				var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = new StringContent(string.Empty) };
				response.Headers.Location = new Uri("https://example.invalid/chat/completions");

				return response;
			});
			var client = CreateClient(handler, PlainPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				async () => await Collect(client.TranslateNamesStreamingAsync(["a.txt"], Language, CancellationToken.None)));

			Assert.AreEqual(AiFailureKind.RequestFailed, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_PresetWithoutStreaming_AsksForTheWholeReply()
		{
			var handler = new StubHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(DelimitedReplyResponse) });
			var client = CreateClient(handler, DelimitedPreset with { SupportsStreaming = false });

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			Assert.AreEqual(1, handler.Requests);

			using var body = JsonDocument.Parse(handler.Bodies[0]);
			Assert.IsFalse(body.RootElement.TryGetProperty("stream", out _));
		}

		[TestMethod]
		public async Task Streaming_RateLimitedBeforeFirstItem_KeepsStreamAndRetriesWithBackoff()
		{
			var handler = new StubHandler(
				() => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") },
				() => EventStream(Frame("文档<SEP>设计书"), "data: [DONE]"));
			var client = CreateClient(handler, DelimitedPreset);
			var started = Stopwatch.StartNew();

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			// A rate limit says nothing about the stream field, so the request waits and asks again with it.
			Assert.IsTrue(started.Elapsed >= TimeSpan.FromMilliseconds(400), $"The retry waited {started.ElapsedMilliseconds} ms.");
			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			Assert.AreEqual(2, handler.Requests);

			using var retried = JsonDocument.Parse(handler.Bodies[1]);
			Assert.IsTrue(retried.RootElement.GetProperty("stream").GetBoolean());
		}

		[TestMethod]
		public async Task Streaming_UnauthorizedBeforeFirstItem_SendsOneRequest()
		{
			var handler = new StubHandler(() => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") });
			var client = CreateClient(handler, DelimitedPreset);

			var error = await Assert.ThrowsExactlyAsync<AiClientException>(
				async () => await Collect(client.TranslateNamesStreamingAsync(["a.txt"], Language, CancellationToken.None)));

			Assert.AreEqual(AiFailureKind.Unauthorized, error.Kind);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_IdleTimeoutBeforeFirstItem_DoesNotRetry()
		{
			// The stream stalls before its first frame, so the reader cancels the read.
			var handler = new StubHandler(() => EventStream(new TailStream([], ConnectionReset, stall: true)));
			var client = CreateClient(handler, DelimitedPreset, streamIdleTimeout: TimeSpan.FromMilliseconds(50));
			var items = new List<AiStreamItem>();
			var started = Stopwatch.StartNew();

			try
			{
				await foreach (var item in client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None))
					items.Add(item);

				Assert.Fail("A stream that stalls must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			// A request that keeps the default timeout would wait a minute for the same stream.
			Assert.IsTrue(started.Elapsed < TimeSpan.FromSeconds(10), $"The idle timeout took {started.ElapsedMilliseconds} ms.");
			Assert.AreEqual(0, items.Count);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_WholeBodyIdleTimeout_DoesNotRetry()
		{
			// A service that answers without a stream sends its headers and then stops, so the read is cancelled.
			var handler = new StubHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new TailStream([], ConnectionReset, stall: true)) });
			var client = CreateClient(handler, JsonPreset, streamIdleTimeout: TimeSpan.FromMilliseconds(50));
			var items = new List<AiStreamItem>();
			var started = Stopwatch.StartNew();

			try
			{
				await foreach (var item in client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None))
					items.Add(item);

				Assert.Fail("A reply that stalls must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			// A request that keeps the default timeout would wait a minute for the same reply.
			Assert.IsTrue(started.Elapsed < TimeSpan.FromSeconds(10), $"The idle timeout took {started.ElapsedMilliseconds} ms.");
			Assert.AreEqual(0, items.Count);
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_StreamErrorBeforeFirstItem_RetriesOnce()
		{
			// The reply arrives with its headers and breaks before its first frame.
			var handler = new StubHandler(
				() => EventStream(new TailStream([], ConnectionReset)),
				() => EventStream(Frame("文档<SEP>设计书"), "data: [DONE]"));
			var client = CreateClient(handler, DelimitedPreset);

			var items = await Collect(client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			Assert.AreEqual(2, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_ErrorAfterFirstItem_DoesNotRetry()
		{
			var stream = new TailStream(Encoding.UTF8.GetBytes(Frame("文档<SEP>") + "\n"), ConnectionReset);
			var handler = new StubHandler(() => EventStream(stream));
			var client = CreateClient(handler, DelimitedPreset);
			var items = new List<AiStreamItem>();

			try
			{
				await foreach (var item in client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None))
					items.Add(item);

				Assert.Fail("A reply that breaks while it is read must not complete.");
			}
			catch (AiClientException ex)
			{
				Assert.AreEqual(AiFailureKind.RequestFailed, ex.Kind);
			}

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(items));
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_StreamCancelledAfterFirstItem_DoesNotRetry()
		{
			// The reader cancels a stream that stalls, which must not be sent again once an item arrived.
			var stream = new TailStream(Encoding.UTF8.GetBytes(Frame("文档<SEP>") + "\n"), new OperationCanceledException());
			var handler = new StubHandler(() => EventStream(stream));
			var client = CreateClient(handler, DelimitedPreset);
			var items = new List<AiStreamItem>();

			try
			{
				await foreach (var item in client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, CancellationToken.None))
					items.Add(item);

				Assert.Fail("A stream that stalls must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(items));
			Assert.AreEqual(1, handler.Requests);
		}

		[TestMethod]
		public async Task Streaming_Cancelled_Stops()
		{
			using var cancellation = new CancellationTokenSource();
			var handler = new StubHandler(() =>
			{
				cancellation.Cancel();

				return EventStream(Frame("文档<SEP>设计书"), "data: [DONE]");
			});
			var client = CreateClient(handler, DelimitedPreset);
			var items = new List<AiStreamItem>();

			try
			{
				await foreach (var item in client.TranslateNamesStreamingAsync(["a.txt", "b.txt"], Language, cancellation.Token))
					items.Add(item);

				Assert.Fail("A cancelled stream must not complete.");
			}
			catch (OperationCanceledException)
			{
			}

			Assert.AreEqual(0, items.Count);
			Assert.AreEqual(1, handler.Requests);
		}

		private static AiClient CreateClient(
			StubHandler handler,
			AiServicePreset preset,
			string endpointUrl = "https://api.example.com/v1",
			string modelName = "model",
			string apiKey = "k",
			TimeSpan? streamIdleTimeout = null)
			=> new(
				new AiServiceConfig(preset, endpointUrl, modelName, apiKey, IsBuiltIn: false, IsExpired: false),
				new HttpClient(handler),
				streamIdleTimeout);

		private static async Task<List<AiStreamItem>> Collect(IAsyncEnumerable<AiStreamItem> items)
		{
			var collected = new List<AiStreamItem>();

			await foreach (var item in items)
				collected.Add(item);

			return collected;
		}

		private static string[] Texts(IReadOnlyList<AiStreamItem> items)
			=> [.. items.Select(item => item.Text)];

		private static int[] Indexes(IReadOnlyList<AiStreamItem> items)
			=> [.. items.Select(item => item.Index)];

		// One frame of an OpenAI compatible stream that carries the given reply text.
		private static string Frame(string content)
			=> "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\""
				+ content.Replace("\\", "\\\\").Replace("\"", "\\\"")
				+ "\"}}]}";

		private static HttpResponseMessage EventStream(params string[] frames)
			=> EventStream(new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", frames) + "\n")));

		private static HttpResponseMessage EventStream(Stream stream)
		{
			var response = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(stream),
			};

			response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");

			return response;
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

			public List<string> Bodies { get; } = [];

			protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				Requests++;
				Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));

				if (_responses.Count is 0)
					throw new InvalidOperationException("The stub handler received an unexpected request.");

				return _responses.Dequeue()();
			}
		}

		// Hands out the given bytes and then ends the read with the given failure, like a connection that breaks.
		private sealed class TailStream : Stream
		{
			private readonly byte[] _head;
			private readonly Exception _failure;
			private readonly bool _stall;
			private int _position;

			public TailStream(byte[] head, Exception failure, bool stall = false)
			{
				_head = head;
				_failure = failure;
				_stall = stall;
			}

			public override bool CanRead => true;

			public override bool CanSeek => false;

			public override bool CanWrite => false;

			public override long Length => _head.Length;

			public override long Position
			{
				get => _position;
				set => throw new NotSupportedException();
			}

			public override int Read(byte[] buffer, int offset, int count)
			{
				int read = ReadHead(buffer.AsSpan(offset, count));

				return read > 0 ? read : throw _failure;
			}

			public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			{
				int read = ReadHead(buffer.Span);

				if (read > 0)
					return read;

				// A stream that stalls is ended by the token of the reader that waits for it.
				if (_stall)
					await Task.Delay(Timeout.Infinite, cancellationToken);

				throw _failure;
			}

			public override void Flush()
			{
			}

			public override long Seek(long offset, SeekOrigin origin)
				=> throw new NotSupportedException();

			public override void SetLength(long value)
				=> throw new NotSupportedException();

			public override void Write(byte[] buffer, int offset, int count)
				=> throw new NotSupportedException();

			private int ReadHead(Span<byte> buffer)
			{
				int count = Math.Min(buffer.Length, _head.Length - _position);

				if (count <= 0)
					return 0;

				_head.AsSpan(_position, count).CopyTo(buffer);
				_position += count;

				return count;
			}
		}
	}
}
