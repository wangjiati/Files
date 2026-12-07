// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The colors a mind map can be drawn in. <see cref="System"/> takes them from the app.
	/// </summary>
	public enum MindMapThemePreset
	{
		System,
		Classic,
		Forest,
		Amber,
		Graphite,
		Violet,
	}

	/// <summary>
	/// The colors of one theme of a mind map, as the page draws them.
	/// </summary>
	public sealed record MindMapPalette(
		string Background,
		string Card,
		string CardStroke,
		string Text,
		string Root,
		string RootText,
		string Connector,
		string Chip,
		string ChipStroke,
		string ChipText,
		string Handle,
		string HandleStroke,
		string Selection,
		string[] Branches);

	/// <summary>
	/// The palettes of the presets of a mind map. Every preset has one for a light and one for a dark
	/// app; <see cref="MindMapThemePreset.System"/> has none, because the app's own brushes are used.
	/// </summary>
	public static class MindMapThemes
	{
		/// <summary>
		/// The palette of a preset for an app that is dark or not, or null for the preset that takes
		/// the colors of the app.
		/// </summary>
		public static MindMapPalette? Resolve(MindMapThemePreset preset, bool isDark)
			=> preset switch
			{
				MindMapThemePreset.Classic => isDark ? ClassicDark : ClassicLight,
				MindMapThemePreset.Forest => isDark ? ForestDark : ForestLight,
				MindMapThemePreset.Amber => isDark ? AmberDark : AmberLight,
				MindMapThemePreset.Graphite => isDark ? GraphiteDark : GraphiteLight,
				MindMapThemePreset.Violet => isDark ? VioletDark : VioletLight,
				_ => null,
			};

		private static MindMapPalette ClassicLight { get; } = new(
			"#F3F6FA", "#FFFFFF", "#D3DCE6", "#1B1B1B", "#0F6CBD", "#FFFFFF", "#93A1B0",
			"#EAF1F8", "#C3D1E0", "#44586C", "#FFFFFF", "#C3D1E0", "#0F6CBD",
			["#0F6CBD", "#C239B8", "#038387", "#CA5010", "#8764B8", "#107C10", "#D13438", "#498205"]);

		private static MindMapPalette ClassicDark { get; } = new(
			"#16191D", "#22272E", "#39414B", "#F2F4F7", "#2E8FE0", "#FFFFFF", "#6E7B89",
			"#2B313A", "#465060", "#C3CCD6", "#2B313A", "#465060", "#4CC2FF",
			["#4CC2FF", "#E37BD0", "#4FD6CE", "#F08A4B", "#A98BEA", "#5AC85A", "#F0605F", "#8FC94A"]);

		private static MindMapPalette ForestLight { get; } = new(
			"#F2F7F2", "#FFFFFF", "#CFDDD0", "#1A241C", "#1E7B3C", "#FFFFFF", "#8FA893",
			"#E8F2E9", "#BFD5C2", "#3F5B45", "#FFFFFF", "#BFD5C2", "#1E7B3C",
			["#1E7B3C", "#0E7C86", "#7A8F1E", "#B8860B", "#2E7D5B", "#8D5B2E", "#4B8B3B", "#6B7A8F"]);

		private static MindMapPalette ForestDark { get; } = new(
			"#131A15", "#1D2620", "#33423A", "#EEF4EF", "#3FA45C", "#06120A", "#637868",
			"#27332B", "#3E4F44", "#BFD0C3", "#27332B", "#3E4F44", "#6BD08C",
			["#6BD08C", "#52C7CF", "#B4C94A", "#E0B04A", "#5FBF95", "#C9935A", "#86C96F", "#9FB0C4"]);

		private static MindMapPalette AmberLight { get; } = new(
			"#FBF6EF", "#FFFFFF", "#E6D9C6", "#2B2118", "#C26A12", "#FFFFFF", "#B5A48D",
			"#F7EEE0", "#E0CDB2", "#6B563C", "#FFFFFF", "#E0CDB2", "#C26A12",
			["#C26A12", "#B3401F", "#A8820C", "#8A6A2E", "#C0567A", "#6E7F2A", "#B85C1E", "#7A5C9E"]);

		private static MindMapPalette AmberDark { get; } = new(
			"#1A1612", "#262019", "#40362A", "#F6F0E7", "#E08A2B", "#1A1206", "#7C6E5C",
			"#30281F", "#4B4033", "#D2C5B2", "#30281F", "#4B4033", "#F0A54A",
			["#F0A54A", "#E8704A", "#D9B84A", "#C9A06A", "#E882A6", "#A9BD5A", "#E39A5C", "#AE94D1"]);

		private static MindMapPalette GraphiteLight { get; } = new(
			"#F7F7F8", "#FFFFFF", "#DEDFE2", "#1F1F21", "#3B3D42", "#FFFFFF", "#A9ACB2",
			"#F0F1F3", "#D8DADF", "#55585F", "#FFFFFF", "#D8DADF", "#3B3D42",
			["#4A4D55", "#6B7078", "#8A8F98", "#55585F", "#7A7F87", "#3F4249", "#9A9FA8", "#646870"]);

		private static MindMapPalette GraphiteDark { get; } = new(
			"#151618", "#1F2124", "#33363B", "#ECEDEF", "#D7D9DE", "#151618", "#6B6F76",
			"#282B2F", "#3C4046", "#BFC3C9", "#282B2F", "#3C4046", "#E6E8EC",
			["#AEB3BC", "#8C919A", "#C6CAD1", "#9AA0A9", "#B8BCC4", "#7D828B", "#D3D6DB", "#A0A5AE"]);

		private static MindMapPalette VioletLight { get; } = new(
			"#F6F3FB", "#FFFFFF", "#DCD3EC", "#1F1A2B", "#6B3FB8", "#FFFFFF", "#A698C0",
			"#EFEAF8", "#D2C6E8", "#4E3F6E", "#FFFFFF", "#D2C6E8", "#6B3FB8",
			["#6B3FB8", "#B03FA6", "#3F6FB8", "#C0567A", "#8F5BD1", "#3F9C8F", "#B8455A", "#5B8F3F"]);

		private static MindMapPalette VioletDark { get; } = new(
			"#17131F", "#221C2E", "#3A314C", "#F1EDF7", "#9A6BE0", "#120A1F", "#6E6484",
			"#2C2439", "#463B5B", "#C6BBD8", "#2C2439", "#463B5B", "#B58CF0",
			["#B58CF0", "#E07AD6", "#7FA9F0", "#EE86A8", "#B895F0", "#6FD0C2", "#F0788C", "#9CCB6C"]);
	}
}
