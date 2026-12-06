// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Files.App.Views.Layouts
{
	// What a web view of a layout page is told. The shapes are records so that the serializer of the
	// app can be generated for them: a portable build has no reflection to serialize with.

	/// <summary>
	/// The map of a page: where every node that is drawn lies, and what it looks like.
	/// </summary>
	internal sealed record MapMessage(
		string Type,
		double Width,
		double Height,
		double Zoom,
		MapMetrics Metrics,
		string Font,
		MapTheme Theme,
		MapNode[] Nodes);

	/// <summary>
	/// The sizes of the zoom step the map is drawn at.
	/// </summary>
	internal sealed record MapMetrics(double FontSize, double IconSize, double NodeHeight, double RowHeight);

	/// <summary>
	/// The colours of the theme the map is drawn in.
	/// </summary>
	internal sealed record MapTheme(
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
	/// One node of the map: its place, its name and the parts it shows.
	/// </summary>
	internal sealed record MapNode(
		int Id,
		int Parent,
		double X,
		double Y,
		double W,
		double H,
		double Cy,
		int Level,
		string Name,
		bool Folder,
		bool Expanded,
		bool Loading,
		bool Handle,
		string? Chip,
		bool Dimmed,
		bool Selected,
		bool Renaming,
		string? Fill,
		string? Stroke,
		string TextColor,
		string? Edge,
		string Icon,
		double NameX,
		double NameW,
		double ChipX,
		double HandleX);

	/// <summary>
	/// The items that are selected, by the numbers of the map they were sent with.
	/// </summary>
	internal sealed record SelectMessage(string Type, int[] Ids);

	/// <summary>
	/// Where the view scrolls to.
	/// </summary>
	internal sealed record ScrollToMessage(string Type, double X, double Y);

	/// <summary>
	/// The node the view scrolls to.
	/// </summary>
	internal sealed record ScrollToNodeMessage(string Type, int Id);

	/// <summary>
	/// The icons the map draws, by the key the nodes name them with.
	/// </summary>
	internal sealed record IconsMessage(string Type, Dictionary<string, string> Items);

	/// <summary>
	/// The node whose name is edited in place, with the text it starts from. An id below zero ends the edit.
	/// </summary>
	internal sealed record RenameMessage(string Type, int Id, string? Text, int Select);

	/// <summary>
	/// The colours the map is drawn in from now on.
	/// </summary>
	internal sealed record ThemeMessage(string Type, MapTheme Theme);

	/// <summary>
	/// The zoom the map is drawn at from now on, in percent.
	/// </summary>
	internal sealed record ZoomMessage(string Type, double Percent);

	[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
	[JsonSerializable(typeof(MapMessage))]
	[JsonSerializable(typeof(SelectMessage))]
	[JsonSerializable(typeof(ScrollToMessage))]
	[JsonSerializable(typeof(ScrollToNodeMessage))]
	[JsonSerializable(typeof(IconsMessage))]
	[JsonSerializable(typeof(RenameMessage))]
	[JsonSerializable(typeof(ThemeMessage))]
	[JsonSerializable(typeof(ZoomMessage))]
	internal partial class WebViewMessageContext : JsonSerializerContext
	{
	}
}
