// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	internal interface IAiTranslationService
	{
		/// <summary>
		/// Occurs when the session of a page starts, progresses or stops.
		/// The event is raised on the UI thread, so handlers can update bound properties directly.
		/// </summary>
		event EventHandler<IShellPage>? SessionChanged;

		/// <summary>
		/// Gets a value that indicates whether the summary service can summarize folders and files.
		/// </summary>
		bool CanSummarize { get; }

		/// <summary>
		/// Gets a value that indicates whether the page has a running translation session.
		/// </summary>
		/// <param name="page">The page to check.</param>
		bool IsRunning(IShellPage page);

		/// <summary>
		/// Gets a value that indicates whether the page has a session that translates its items, as
		/// opposed to one that only summarizes files.
		/// </summary>
		/// <param name="page">The page to check.</param>
		bool IsTranslating(IShellPage page);

		/// <summary>
		/// Gets a value that indicates whether the session of the page takes a summary of files into its
		/// queue, which a session that follows a source does while it translates.
		/// </summary>
		/// <param name="page">The page to check.</param>
		bool QueuesSummaries(IShellPage page);

		/// <summary>
		/// Gets the number of translated items and the number of items in the session of the page.
		/// </summary>
		/// <param name="page">The page to check.</param>
		(int Done, int Total) GetProgress(IShellPage page);

		/// <summary>
		/// Translates and summarizes the items of the current folder of the page.
		/// </summary>
		/// <param name="page">The page to translate.</param>
		Task StartAsync(IShellPage page);

		/// <summary>
		/// Stops the session of the page, keeping the results that already arrived.
		/// </summary>
		/// <param name="page">The page to stop.</param>
		void Stop(IShellPage page);

		/// <summary>
		/// Generates the AI summary of the given files of the page.
		/// </summary>
		/// <param name="page">The page that owns the files.</param>
		/// <param name="files">The files to summarize.</param>
		Task GenerateFileSummariesAsync(IShellPage page, IReadOnlyList<ListedItem> files);
	}
}
