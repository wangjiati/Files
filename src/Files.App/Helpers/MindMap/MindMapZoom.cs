// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The five size steps of the mind map, like the size slider of the other layouts.
	/// </summary>
	public enum MindMapZoomLevel
	{
		Compact75 = 0,
		Small90 = 1,
		Normal100 = 2,
		Large115 = 3,
		Relaxed130 = 4,
	}

	/// <summary>
	/// The sizes of one zoom step. Nodes are between <see cref="MinColumnWidth"/> and
	/// <see cref="MaxColumnWidth"/> wide, and a column starts <see cref="ColumnGap"/> after the
	/// widest node of the level before it.
	/// </summary>
	public sealed record MindMapZoomMetrics(
		int Percent, double RowHeight, double NodeHeight, double FontSize, double IconSize,
		double ColumnGap, double Padding, double MinColumnWidth, double MaxColumnWidth)
	{
		public const MindMapZoomLevel DefaultLevel = MindMapZoomLevel.Normal100;

		/// <summary>
		/// The metrics of a step. A value outside the five steps is the default step.
		/// </summary>
		public static MindMapZoomMetrics Get(MindMapZoomLevel level) => level switch
		{
			MindMapZoomLevel.Compact75 => new(75, 24, 22, 12, 14, 44, 16, 55, 206),
			MindMapZoomLevel.Small90 => new(90, 28, 25, 13, 15, 50, 20, 59, 223),
			MindMapZoomLevel.Normal100 => new(100, 32, 28, 14, 16, 56, 24, 64, 240),
			MindMapZoomLevel.Large115 => new(115, 36, 31, 15, 17, 62, 28, 69, 257),
			MindMapZoomLevel.Relaxed130 => new(130, 40, 34, 16, 18, 68, 32, 73, 274),
			_ => Get(DefaultLevel),
		};
	}
}
