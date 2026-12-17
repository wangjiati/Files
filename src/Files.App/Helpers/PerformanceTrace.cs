// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Files.App.Helpers
{
	/// <summary>
	/// Optional startup/navigation timestamps, enabled with FILES_PERF_TRACE=1.
	/// </summary>
	/// <remarks>
	/// Elapsed values are milliseconds since the process was created, so the marks of a run can be
	/// compared with the launch time measured outside the process.
	/// </remarks>
	internal static class PerformanceTrace
	{
		internal static readonly bool IsEnabled = Environment.GetEnvironmentVariable("FILES_PERF_TRACE") == "1";
		private static readonly Stopwatch Watch = Stopwatch.StartNew();
		private static readonly long ProcessStartOffsetMs = IsEnabled ? GetProcessStartOffsetMs() : 0;
		private static readonly Lock Gate = new();
		private static readonly List<(string Stage, long Elapsed)> Pending = [];
		private static ILogger? Sink;

		private static long GetProcessStartOffsetMs()
		{
			try
			{
				using var process = Process.GetCurrentProcess();
				return (long)(DateTime.Now - process.StartTime).TotalMilliseconds;
			}
			catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
			{
				return 0;
			}
		}

		internal static void Attach(ILogger logger)
		{
			if (!IsEnabled)
				return;

			(string Stage, long Elapsed)[] pending;
			lock (Gate)
			{
				Sink = logger;
				pending = Pending.ToArray();
				Pending.Clear();
			}

			foreach (var (stage, elapsed) in pending)
				logger.LogInformation("PerfTrace: {Stage} +{Elapsed}ms", stage, elapsed);
		}

		public static void Mark(string stage)
		{
			if (!IsEnabled)
				return;

			var elapsed = ProcessStartOffsetMs + Watch.ElapsedMilliseconds;
			ILogger? logger;
			lock (Gate)
			{
				logger = Sink;
				if (logger is null)
				{
					Pending.Add((stage, elapsed));
					return;
				}
			}

			logger.LogInformation("PerfTrace: {Stage} +{Elapsed}ms", stage, elapsed);
		}
	}
}
