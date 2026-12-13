// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	internal sealed record AiChatMessage(string Role, string Content);

	internal sealed record AiPromptItem(string Name, string? Size, IReadOnlyList<string>? Children, string? Head);

	internal sealed record AiReplyItem(string? Translation, string? Summary);

	/// <summary>
	/// Holds what one folder is described by.
	/// </summary>
	/// <param name="Name">The name of the folder.</param>
	/// <param name="Children">The names of the entries the folder holds.</param>
	internal sealed record AiFolderDescriptor(string Name, IReadOnlyList<string> Children);

	/// <summary>
	/// Holds what one file is described by.
	/// </summary>
	/// <param name="Name">The name of the file.</param>
	/// <param name="Size">The size of the file, or null when it is unknown.</param>
	/// <param name="Head">The beginning of the file, or null when it is not read.</param>
	internal sealed record AiFileDescriptor(string Name, string? Size, string? Head);

	internal static class AiPrompts
	{
		/// <summary>
		/// The delimiter between the items of a delimited reply.
		/// </summary>
		internal const string Separator = "<SEP>";

		private const string SystemRole = "system";
		private const string UserRole = "user";

		/// <summary>
		/// Builds the messages that ask for one translation per name, separated by the delimiter.
		/// </summary>
		/// <param name="languageName">The name of the language the AI replies in.</param>
		/// <param name="names">The names to translate.</param>
		public static IReadOnlyList<AiChatMessage> BuildDelimitedTranslation(string languageName, IReadOnlyList<string> names)
			=> [
				new AiChatMessage(SystemRole, "你是一个专业的翻译助手。"),
				new AiChatMessage(UserRole, $"请把下面用 `{Separator}` 分隔的每一项翻译成{languageName}。输出必须包含相同数量的项，用 `{Separator}` 分隔，顺序与输入一致，只输出翻译结果，不要输出解释。\n\n{string.Join(Separator, names)}"),
			];

		/// <summary>
		/// Builds the messages that ask for one JSON object per translated name.
		/// </summary>
		/// <param name="languageName">The name of the language the AI replies in.</param>
		/// <param name="names">The names to translate.</param>
		public static IReadOnlyList<AiChatMessage> BuildJsonTranslation(string languageName, IReadOnlyList<string> names)
		{
			string system = $"You translate file and folder names into {languageName}. Reply with JSON only: an array of objects `{{\"i\": <index>, \"t\": <translated name>}}`, one per input item, in the same order. Keep the file extension and separators such as ., _ and - unchanged. If a name is already in {languageName}, or is a technical identifier that should not be translated (for example .gitignore, LICENSE, package.json), return it unchanged. Do not add explanations.";
			string user = JsonSerializer.Serialize(names.Select(name => new AiPromptItem(name, null, null, null)).ToArray(), AiJsonContext.Default.AiPromptItemArray);

			return [new AiChatMessage(SystemRole, system), new AiChatMessage(UserRole, user)];
		}

		/// <summary>
		/// Builds the messages that ask for one JSON object per summarized folder.
		/// </summary>
		/// <param name="languageName">The name of the language the AI replies in.</param>
		/// <param name="folders">The folders to summarize.</param>
		/// <param name="maxChildren">The number of child names one folder may carry, or zero for none.</param>
		public static IReadOnlyList<AiChatMessage> BuildFolderSummary(string languageName, IReadOnlyList<AiFolderDescriptor> folders, int maxChildren)
		{
			string system = $"You describe what each folder is for, in {languageName}, in one short sentence of at most 30 characters. Reply with JSON only: an array of objects `{{\"i\": <index>, \"s\": <summary>}}`, one per input folder, in the same order. Do not add explanations.";
			var payload = folders
				.Select(folder => new AiPromptItem(folder.Name, null, TakeChildren(folder.Children, maxChildren), null))
				.ToArray();
			string user = JsonSerializer.Serialize(payload, AiJsonContext.Default.AiPromptItemArray);

			return [new AiChatMessage(SystemRole, system), new AiChatMessage(UserRole, user)];
		}

		/// <summary>
		/// Builds the messages that ask for the summary of one file.
		/// </summary>
		/// <param name="languageName">The name of the language the AI replies in.</param>
		/// <param name="file">The file to summarize.</param>
		public static IReadOnlyList<AiChatMessage> BuildFileSummary(string languageName, AiFileDescriptor file)
		{
			string system = $"You describe what a file is, in {languageName}, in one short sentence of at most 30 characters (or 12 words). Reply with JSON only: an array with a single object {{\"i\": 0, \"t\": \"\", \"s\": <summary>}}. If file content is not provided, infer from the name, extension and size only. Do not add explanations.";
			string user = JsonSerializer.Serialize(new[] { new AiPromptItem(file.Name, file.Size, null, file.Head) }, AiJsonContext.Default.AiPromptItemArray);

			return [new AiChatMessage(SystemRole, system), new AiChatMessage(UserRole, user)];
		}

		private static IReadOnlyList<string>? TakeChildren(IReadOnlyList<string> children, int maxChildren)
			=> maxChildren <= 0
				? null
				: children.Count > maxChildren ? children.Take(maxChildren).ToArray() : children;
	}
}
