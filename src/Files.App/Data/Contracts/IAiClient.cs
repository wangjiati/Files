// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;

namespace Files.App.Data.Contracts
{
	internal interface IAiClient
	{
		/// <summary>
		/// Gets a value that indicates whether the service can summarize folders and files.
		/// </summary>
		bool SupportsSummary { get; }

		/// <summary>
		/// Gets the number of items one request may carry.
		/// </summary>
		int MaxBatchSize { get; }

		/// <summary>
		/// Translates the given item names and returns one value per name.
		/// </summary>
		/// <param name="names">The names to translate.</param>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		Task<IReadOnlyList<string?>> TranslateNamesAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken);

		/// <summary>
		/// Summarizes the given folders and returns one value per folder.
		/// </summary>
		/// <param name="folders">The folders to summarize.</param>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		Task<IReadOnlyList<string?>> SummarizeFoldersAsync(IReadOnlyList<AiFolderDescriptor> folders, string targetLanguage, CancellationToken cancellationToken);

		/// <summary>
		/// Translates the given item names and returns each translation as it arrives.
		/// </summary>
		/// <param name="names">The names to translate.</param>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		/// <returns>The items of the reply, each carrying the index of the name it belongs to.</returns>
		IAsyncEnumerable<AiStreamItem> TranslateNamesStreamingAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken);

		/// <summary>
		/// Summarizes the given folders and returns each summary as it arrives.
		/// </summary>
		/// <param name="folders">The folders to summarize.</param>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		/// <returns>The items of the reply, each carrying the index of the folder it belongs to.</returns>
		IAsyncEnumerable<AiStreamItem> SummarizeFoldersStreamingAsync(IReadOnlyList<AiFolderDescriptor> folders, string targetLanguage, CancellationToken cancellationToken);

		/// <summary>
		/// Summarizes one file and returns its summary, or an empty string when the reply has none.
		/// </summary>
		/// <param name="file">The file to summarize.</param>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		Task<string> SummarizeFileAsync(AiFileDescriptor file, string targetLanguage, CancellationToken cancellationToken);

		/// <summary>
		/// Sends a small request to find out whether the service answers.
		/// </summary>
		/// <param name="targetLanguage">The language code the service replies in.</param>
		/// <param name="cancellationToken">The token to cancel the request.</param>
		Task TestAsync(string targetLanguage, CancellationToken cancellationToken);
	}
}
