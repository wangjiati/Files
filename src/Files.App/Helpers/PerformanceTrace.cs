// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Files.App.Helpers
{
	/// <summary>
	/// Optional startup/navigation timestamps, enabled with FILES_PERF_TRACE=1.
	/// </summary>
	internal static class PerformanceTrace
	{
		private static readonly bool IsEnabled = Environment.GetEnvironmentVariable("FILES_PERF_TRACE") == "1";
		private static readonly Stopwatch Watch = Stopwatch.StartNew();

		public static void Mark(string stage)
		{
			if (!IsEnabled)
				return;

			App.Logger?.LogInformation("PerfTrace: {Stage} +{Elapsed}ms", stage, Watch.ElapsedMilliseconds);
		}
	}
}
