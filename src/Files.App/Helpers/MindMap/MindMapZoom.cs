// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The sizes of the mind map at its natural size. The zoom of the map scales what is drawn, so that
	/// the layout is always made at these sizes. Nodes are between <see cref="MinColumnWidth"/> and
	/// <see cref="MaxColumnWidth"/> wide, and a column starts <see cref="ColumnGap"/> after the
	/// widest node of the level before it.
	/// </summary>
	public sealed record MindMapZoomMetrics(
		int Percent, double RowHeight, double NodeHeight, double FontSize, double IconSize,
		double ColumnGap, double Padding, double MinColumnWidth, double MaxColumnWidth)
	{
		/// <summary>
		/// The smallest zoom of the map, in percent.
		/// </summary>
		public const double MinPercent = 10;

		/// <summary>
		/// The largest zoom of the map, in percent.
		/// </summary>
		public const double MaxPercent = 1000;

		/// <summary>
		/// The zoom of a map nobody chose one for, in percent.
		/// </summary>
		public const double DefaultPercent = 100;

		// The zooms a step lands on. They are about a quarter apart, and the natural size is one of them, so
		// that it can always be reached again
		private static readonly double[] Steps =
		[
			10, 15, 20, 25, 33, 40, 50, 60, 75, 90, 100, 110, 125, 150, 175, 200, 250, 300, 400, 500, 600, 750, 1000,
		];

		/// <summary>
		/// The metrics of the natural size.
		/// </summary>
		public static MindMapZoomMetrics Natural { get; } = new(100, 32, 28, 14, 16, 56, 24, 64, 240);

		/// <summary>
		/// The zoom one step away from a zoom, in percent. A zoom that is not one of the steps goes to the
		/// nearest step in the direction it is asked to go.
		/// </summary>
		public static double Step(double percent, int direction)
		{
			if (direction > 0)
			{
				foreach (var step in Steps)
					if (step > percent + 0.5)
						return step;

				return MaxPercent;
			}

			if (direction < 0)
			{
				for (var index = Steps.Length - 1; index >= 0; index--)
					if (Steps[index] < percent - 0.5)
						return Steps[index];

				return MinPercent;
			}

			return Math.Clamp(percent, MinPercent, MaxPercent);
		}
	}
}
