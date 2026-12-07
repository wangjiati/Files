// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Text;

namespace Files.App.Helpers
{
	/// <summary>
	/// The last places the app was at. A fault that comes from native code arrives without a stack of
	/// its own, and the places that can let one escape are callbacks of the framework: the marks tell
	/// which of them was running when the app went down.
	/// </summary>
	internal static class CrashBreadcrumbs
	{
		private const int Capacity = 64;

		private static readonly string[] marks = new string[Capacity];
		private static int next = -1;

		/// <summary>
		/// Records that the app is at a place. The marks of the last calls are kept, the older ones are dropped.
		/// </summary>
		public static void Mark(string place)
		{
			var slot = (uint)Interlocked.Increment(ref next) % Capacity;
			marks[slot] = $"{DateTime.Now:HH:mm:ss.fff} {place}";
		}

		/// <summary>
		/// The marks that are still kept, the oldest first.
		/// </summary>
		public static string Dump()
		{
			var builder = new StringBuilder();
			var last = Volatile.Read(ref next);

			for (var i = Math.Max(0, last - Capacity + 1); i <= last; i++)
			{
				if (marks[(uint)i % Capacity] is { } mark)
					builder.AppendLine(mark);
			}

			return builder.ToString();
		}
	}
}
