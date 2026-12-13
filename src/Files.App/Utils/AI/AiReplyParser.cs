// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	internal static class AiReplyParser
	{
		/// <summary>
		/// Parses the JSON array of an AI reply into one item per expected input item.
		/// </summary>
		/// <param name="reply">The raw reply, which may contain text around the JSON array.</param>
		/// <param name="expectedCount">The number of input items.</param>
		/// <param name="items">The parsed items, which are <see langword="null"/> where the reply has no usable entry.</param>
		/// <returns><see langword="true"/> when the reply contains a JSON array.</returns>
		public static bool TryParseBatchReply(string reply, int expectedCount, out IReadOnlyList<AiReplyItem?> items)
		{
			items = [];

			if (string.IsNullOrEmpty(reply))
				return false;

			int start = reply.IndexOf('[');
			int end = reply.LastIndexOf(']');

			if (start < 0 || end <= start)
				return false;

			try
			{
				using var document = JsonDocument.Parse(reply[start..(end + 1)]);

				if (document.RootElement.ValueKind is not JsonValueKind.Array)
					return false;

				var parsed = new AiReplyItem?[expectedCount];

				foreach (var element in document.RootElement.EnumerateArray())
				{
					if (element.ValueKind is not JsonValueKind.Object)
						continue;

					if (!element.TryGetProperty("i", out var indexElement) || !indexElement.TryGetInt32(out int index))
						continue;

					// Out of range and duplicate indexes leave their slot empty.
					if (index < 0 || index >= expectedCount || parsed[index] is not null)
						continue;

					parsed[index] = new AiReplyItem(GetString(element, "t"), GetString(element, "s"));
				}

				items = parsed;
				return true;
			}
			catch (JsonException)
			{
				items = [];
				return false;
			}
		}

		/// <summary>
		/// Parses a reply whose items are separated by a delimiter into one segment per expected item.
		/// </summary>
		/// <param name="reply">The raw reply, which may contain prose on the lines around the items.</param>
		/// <param name="expectedCount">The number of input items.</param>
		/// <param name="segments">The parsed segments, which are trimmed.</param>
		/// <returns><see langword="true"/> when the reply contains exactly one segment per expected item.</returns>
		public static bool TryParseDelimited(string reply, int expectedCount, out IReadOnlyList<string> segments)
		{
			segments = [];

			if (string.IsNullOrEmpty(reply))
				return false;

			var parsed = StripProseLines(reply)
				.Split(AiPrompts.Separator, StringSplitOptions.None)
				.Select(segment => segment.Trim())
				.ToList();

			// An empty segment around the reply is not an item.
			while (parsed.Count > 0 && parsed[0].Length is 0)
				parsed.RemoveAt(0);

			while (parsed.Count > 0 && parsed[^1].Length is 0)
				parsed.RemoveAt(parsed.Count - 1);

			if (parsed.Count != expectedCount)
				return false;

			segments = parsed;
			return true;
		}

		// Text on lines that carry no delimiter is prose the prompt asked not to send.
		private static string StripProseLines(string reply)
		{
			int first = reply.IndexOf(AiPrompts.Separator, StringComparison.Ordinal);

			if (first < 0)
				return reply;

			int last = reply.LastIndexOf(AiPrompts.Separator, StringComparison.Ordinal);
			int start = reply.LastIndexOf('\n', first) + 1;
			int end = reply.IndexOf('\n', last);

			return end < 0 ? reply[start..] : reply[start..end];
		}

		private static string? GetString(JsonElement element, string propertyName)
			=> element.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.String
				? value.GetString()
				: null;
	}
}
