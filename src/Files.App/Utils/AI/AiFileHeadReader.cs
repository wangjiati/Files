// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Reads the beginning of a text file so that the AI can summarize what the file contains.
	/// </summary>
	internal static class AiFileHeadReader
	{
		private const int MaxHeadBytes = 8192;

		private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
		{
			string.Empty,
			".md",
			".txt",
			".json",
			".cs",
			".sql",
			".log",
			".yaml",
			".yml",
			".csv",
			".html",
			".htm",
			".xml",
			".gitignore",
		};

		/// <summary>
		/// Gets a value that indicates whether the extension belongs to a text file.
		/// </summary>
		/// <param name="extension">The extension including the leading period, or an empty string.</param>
		public static bool IsTextFile(string extension)
			=> TextExtensions.Contains(extension);

		/// <summary>
		/// Reads at most the first 8192 bytes of a file and decodes them as text.
		/// </summary>
		/// <param name="path">The path of the file to read.</param>
		/// <param name="cancellationToken">The token to cancel the read.</param>
		/// <returns>The decoded head, or <see langword="null"/> when the file cannot be read.</returns>
		public static async Task<string?> ReadHeadAsync(string path, CancellationToken cancellationToken = default)
		{
			try
			{
				using var stream = new SystemIO.FileStream(path, SystemIO.FileMode.Open, SystemIO.FileAccess.Read, SystemIO.FileShare.ReadWrite | SystemIO.FileShare.Delete);

				var buffer = new byte[MaxHeadBytes];
				int total = 0;

				while (total < buffer.Length)
				{
					int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken);

					if (read == 0)
						break;

					total += read;
				}

				return TextFileEncoding.Decode(total == buffer.Length ? buffer : buffer[..total]);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException or ArgumentException)
			{
				return null;
			}
		}
	}
}
