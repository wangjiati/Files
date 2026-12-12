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

		private static string? GetString(JsonElement element, string propertyName)
			=> element.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.String
				? value.GetString()
				: null;
	}
}
