// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Enums;
using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiSseReaderTests
	{
		[TestMethod]
		public async Task ReadTextDeltas_OpenAi_ReadsDeltaContent()
		{
			var stream = new StubStream(Sse(
				"""data: {"choices":[{"index":0,"delta":{"content":"文档"}}]}""",
				"""data: {"choices":[{"index":0,"delta":{"content":"设计书"}}]}""",
				"data: [DONE]"));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, await ReadAll(stream, AiApiType.OpenAiCompatible));
		}

		[TestMethod]
		public async Task ReadTextDeltas_IgnoresReasoningContent()
		{
			var stream = new StubStream(Sse(
				"""data: {"choices":[{"index":0,"delta":{"reasoning_content":"先想一想","content":"文档"}}]}""",
				"""data: {"choices":[{"index":0,"delta":{"reasoning_content":"继续想"}}]}""",
				"""data: {"choices":[{"index":0,"delta":{"content":"设计书"}}]}""",
				"data: [DONE]"));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, await ReadAll(stream, AiApiType.OpenAiCompatible));
		}

		[TestMethod]
		public async Task ReadTextDeltas_Anthropic_ReadsContentBlockDeltaText()
		{
			var stream = new StubStream(Sse(
				"""data: {"type":"message_start","message":{"id":"1"}}""",
				"""data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"文档"}}""",
				"""data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"设计书"}}""",
				"""data: {"type":"message_stop"}"""));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, await ReadAll(stream, AiApiType.AnthropicMessages));
		}

		[TestMethod]
		public async Task ReadTextDeltas_HandlesDataPrefixWithoutSpace_AndComments()
		{
			var stream = new StubStream(Sse(
				": keep-alive",
				"""data:{"choices":[{"index":0,"delta":{"content":"无空格"}}]}""",
				string.Empty,
				"event: message",
				"""data: {"choices":[{"index":0,"delta":{"content":"有空格"}}]}""",
				"id: 42"));

			CollectionAssert.AreEqual(new[] { "无空格", "有空格" }, await ReadAll(stream, AiApiType.OpenAiCompatible));
		}

		[TestMethod]
		public async Task ReadTextDeltas_StopsAtDoneSentinel()
		{
			var stream = new StubStream(Sse(
				"""data: {"choices":[{"index":0,"delta":{"content":"文档"}}]}""",
				"data: [DONE]",
				"""data: {"choices":[{"index":0,"delta":{"content":"不应读取"}}]}"""));

			CollectionAssert.AreEqual(new[] { "文档" }, await ReadAll(stream, AiApiType.OpenAiCompatible));
		}

		[TestMethod]
		public async Task ReadTextDeltas_InvalidUtf8_DoesNotThrow()
		{
			byte[] head = Encoding.UTF8.GetBytes("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"");
			byte[] tail = Encoding.UTF8.GetBytes("\"}}]}");
			// 0xC3 promises a continuation byte that 0x28 is not.
			var stream = new StubStream([.. head, 0xC3, 0x28, .. tail]);

			var deltas = await ReadAll(stream, AiApiType.OpenAiCompatible);

			Assert.AreEqual(1, deltas.Count);
			StringAssert.Contains(deltas[0], "\uFFFD");
		}

		[TestMethod]
		public async Task ReadTextDeltas_IdleTimeout_Cancels()
		{
			using var stream = new StalledStream();

			try
			{
				await foreach (var _ in AiSseReader.ReadTextDeltasAsync(stream, AiApiType.OpenAiCompatible, CancellationToken.None, idleTimeout: TimeSpan.FromMilliseconds(50)))
					Assert.Fail("A stream that stalls must not hand out a delta.");

				Assert.Fail("A stream that stalls must not complete.");
			}
			catch (OperationCanceledException)
			{
			}
		}

		private static byte[] Sse(params string[] lines)
			=> Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");

		private static async Task<List<string>> ReadAll(Stream stream, AiApiType type)
		{
			var deltas = new List<string>();

			await foreach (var delta in AiSseReader.ReadTextDeltasAsync(stream, type, CancellationToken.None))
				deltas.Add(delta);

			return deltas;
		}

		// Hands out one byte per read, so that every line reaches the reader in pieces.
		private sealed class StubStream : Stream
		{
			private readonly byte[] _bytes;
			private int _position;

			public StubStream(byte[] bytes)
			{
				_bytes = bytes;
			}

			public override bool CanRead => true;

			public override bool CanSeek => false;

			public override bool CanWrite => false;

			public override long Length => _bytes.Length;

			public override long Position
			{
				get => _position;
				set => throw new NotSupportedException();
			}

			public override int Read(byte[] buffer, int offset, int count)
				=> Read(buffer.AsSpan(offset, count));

			public override int Read(Span<byte> buffer)
			{
				int count = Math.Min(buffer.Length, _bytes.Length - _position);

				if (count <= 0)
					return 0;

				_bytes.AsSpan(_position, count).CopyTo(buffer);
				_position += count;

				return count;
			}

			public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
			{
				cancellationToken.ThrowIfCancellationRequested();

				return Task.FromResult(Read(buffer, offset, count));
			}

			public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			{
				cancellationToken.ThrowIfCancellationRequested();

				return ValueTask.FromResult(Read(buffer.Span));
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
		}

		// A stream that never hands out a byte, like a service that stops sending.
		private sealed class StalledStream : Stream
		{
			public override bool CanRead => true;

			public override bool CanSeek => false;

			public override bool CanWrite => false;

			public override long Length => 0;

			public override long Position
			{
				get => 0;
				set => throw new NotSupportedException();
			}

			public override int Read(byte[] buffer, int offset, int count)
				=> throw new NotSupportedException();

			public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			{
				await Task.Delay(Timeout.Infinite, cancellationToken);

				return 0;
			}

			public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
			{
				await Task.Delay(Timeout.Infinite, cancellationToken);

				return 0;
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
		}
	}
}
