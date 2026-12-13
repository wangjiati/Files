// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Reads the text of a reply that a service sends as a server-sent event stream.
	/// </summary>
	internal static class AiSseReader
	{
		private const string DataPrefix = "data:";
		private const string DoneSentinel = "[DONE]";
		private const string AnthropicTextFrame = "content_block_delta";
		private const int MaxLoggedFrameLength = 512;

		internal static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(60);

		/// <summary>
		/// Reads the text deltas of a server-sent event stream.
		/// </summary>
		/// <param name="stream">The stream that holds the reply.</param>
		/// <param name="type">The API the service speaks.</param>
		/// <param name="cancellationToken">The token to cancel the read.</param>
		/// <param name="idleTimeout">The time one line may take to arrive, or null for 60 seconds.</param>
		/// <returns>The text of every frame that carries a piece of the reply.</returns>
		public static async IAsyncEnumerable<string> ReadTextDeltasAsync(Stream stream, AiApiType type, [EnumeratorCancellation] CancellationToken cancellationToken, TimeSpan? idleTimeout = null)
		{
			// A byte sequence the service did not send as UTF-8 must not end the reply.
			using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);

			while (true)
			{
				string? line = await ReadLineAsync(reader, idleTimeout ?? DefaultIdleTimeout, cancellationToken);

				if (line is null)
					yield break;

				// A line that starts with a colon keeps the connection alive, and a line without data belongs to no frame.
				if (line.Length is 0 || line[0] is ':' || !line.StartsWith(DataPrefix, StringComparison.Ordinal))
					continue;

				string data = line[DataPrefix.Length..].Trim();

				if (data.Length is 0)
					continue;

				if (data is DoneSentinel)
					yield break;

				if (TryGetText(data, type, out string text))
					yield return text;
			}
		}

		// A stream that stops sending is cancelled the way a caller cancels a request.
		private static async Task<string?> ReadLineAsync(StreamReader reader, TimeSpan idleTimeout, CancellationToken cancellationToken)
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(idleTimeout);

			return await reader.ReadLineAsync(timeout.Token);
		}

		private static bool TryGetText(string data, AiApiType type, out string text)
		{
			text = string.Empty;

			try
			{
				using var document = JsonDocument.Parse(data);
				var root = document.RootElement;

				if (root.ValueKind is not JsonValueKind.Object)
					return false;

				if (type is AiApiType.AnthropicMessages)
				{
					// Only the text of a content block is the reply; the other frames describe the message itself.
					if (!root.TryGetProperty("type", out var frameType) || frameType.ValueKind is not JsonValueKind.String || frameType.GetString() is not AnthropicTextFrame)
						return false;

					return TryGetString(root, "delta", "text", out text);
				}

				if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind is not JsonValueKind.Array || choices.GetArrayLength() is 0)
					return false;

				var choice = choices[0];

				// A service that thinks before it replies sends the reasoning in a field of its own, which is not the reply.
				return choice.ValueKind is JsonValueKind.Object && TryGetString(choice, "delta", "content", out text);
			}
			catch (JsonException ex)
			{
				App.Logger?.LogWarning(ex, "An AI stream frame could not be read: {Frame}", data.Length > MaxLoggedFrameLength ? data[..MaxLoggedFrameLength] : data);

				return false;
			}
		}

		private static bool TryGetString(JsonElement element, string propertyName, string textName, out string text)
		{
			text = string.Empty;

			if (!element.TryGetProperty(propertyName, out var inner) || inner.ValueKind is not JsonValueKind.Object)
				return false;

			if (!inner.TryGetProperty(textName, out var value) || value.ValueKind is not JsonValueKind.String)
				return false;

			text = value.GetString() ?? string.Empty;

			return true;
		}
	}
}
