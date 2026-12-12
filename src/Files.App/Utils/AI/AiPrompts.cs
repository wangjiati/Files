// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	internal enum AiPromptKind
	{
		TranslateAndSummarizeFolders,
		SummarizeFiles,
	}

	internal sealed record AiChatMessage(string Role, string Content);

	internal sealed record AiPromptItem(string Name, string? Size, IReadOnlyList<string>? Children, string? Head);

	internal sealed record AiReplyItem(string? Translation, string? Summary);

	internal static class AiPrompts
	{
		private const int MaxChildren = 50;

		private const string SystemRole = "system";
		private const string UserRole = "user";

		/// <summary>
		/// Builds the system and user messages for the given prompt kind.
		/// </summary>
		/// <param name="kind">The kind of the requested reply.</param>
		/// <param name="languageName">The name of the language the AI replies in.</param>
		/// <param name="items">The items to send.</param>
		public static IReadOnlyList<AiChatMessage> BuildMessages(AiPromptKind kind, string languageName, IReadOnlyList<AiPromptItem> items)
		{
			string system = kind is AiPromptKind.TranslateAndSummarizeFolders
				? $"You translate file and folder names into {languageName}. For each input item, also write a one-sentence summary (at most 30 characters, or 12 words) describing what the folder is for; items without children are files, so their summary must be an empty string. Reply with JSON only: an array of objects {{\"i\": <index>, \"t\": <translated name>, \"s\": <summary>}}, one per input item, in the same order. Keep the file extension and separators such as ., _ and - unchanged. If a name is already in {languageName}, or is a technical identifier that should not be translated (for example .gitignore, LICENSE, package.json), return it unchanged. Do not add explanations."
				: $"You describe what a file is, in {languageName}, in one short sentence of at most 30 characters (or 12 words). Reply with JSON only: an array with a single object {{\"i\": 0, \"t\": \"\", \"s\": <summary>}}. If file content is not provided, infer from the name, extension and size only. Do not add explanations.";

			string user = JsonSerializer.Serialize(BuildPayload(items), AiJsonContext.Default.AiPromptItemArray);

			return [new AiChatMessage(SystemRole, system), new AiChatMessage(UserRole, user)];
		}

		private static AiPromptItem[] BuildPayload(IReadOnlyList<AiPromptItem> items)
		{
			var payload = new AiPromptItem[items.Count];

			for (int index = 0; index < items.Count; index++)
			{
				var item = items[index];
				payload[index] = item.Children is { Count: > MaxChildren } children
					? item with { Children = children.Take(MaxChildren).ToArray() }
					: item;
			}

			return payload;
		}
	}
}
