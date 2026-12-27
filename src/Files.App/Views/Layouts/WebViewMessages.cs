// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Files.App.Views.Layouts
{
	// What a web view of a layout page is told. The shapes are records so that the serializer of the
	// app can be generated for them: a portable build has no reflection to serialize with.

	/// <summary>
	/// The map of a page: where every node that is drawn lies, what it looks like and what joins it. The
	/// view follows the root when the map changes if <see cref="AnchorRoot"/> is set, which a map that grows
	/// to the left or both ways needs: its root moves whenever the map gets wider, as the root of a timeline
	/// does that stands upright or runs backwards.
	/// <see cref="Labels"/> holds the times of a timeline, which no other structure has.
	/// </summary>
	internal sealed record MapMessage(
		string Type,
		double Width,
		double Height,
		double Zoom,
		MapMetrics Metrics,
		MapStyle Style,
		string Font,
		MindMapPalette Theme,
		MapNode[] Nodes,
		MapEdge[] Edges,
		string TranslationFont = "",
		bool AnchorRoot = false,
		MapLabel[]? Labels = null);

	/// <summary>
	/// The time of an item on the axis of a timeline: the box the text is drawn in, aligned to the right
	/// edge of the box when <see cref="End"/> is set.
	/// </summary>
	internal sealed record MapLabel(double X, double Y, double W, double H, string Text, bool End);

	/// <summary>
	/// The sizes of the zoom step the map is drawn at.
	/// </summary>
	internal sealed record MapMetrics(double FontSize, double IconSize, double NodeHeight, double RowHeight);

	/// <summary>
	/// The shapes of the map: the radius of the corners of a card, the width of the lines that join
	/// the cards and the width of the border of a card.
	/// </summary>
	internal sealed record MapStyle(double CornerRadius, double ConnectorWidth, double BorderWidth);

	/// <summary>
	/// One line of the map. <see cref="Kind"/> is the way it is drawn: a curve through two points,
	/// a polyline through its points, or a brace that spans a group.
	/// </summary>
	internal sealed record MapEdge(string Kind, string Color, double[] Points);

	/// <summary>
	/// One node of the map: its place, its name and the parts it shows. A node that writes its name
	/// upright puts its parts one below the other, and the page reads them by their y.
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
		bool More,
		bool Dimmed,
		bool Selected,
		bool Renaming,
		string? Fill,
		string? Stroke,
		string TextColor,
		string Icon,
		bool Upright,
		double IconX,
		double IconY,
		double NameX,
		double NameY,
		double NameW,
		double NameH,
		double HandleX,
		double HandleY,
		string? Translation = null,
		string? Summary = null,
		string? TranslationError = null,
		string? SummaryError = null,
		double TranslationY = 0,
		double SummaryY = 0,
		bool HandleLeft = false,
		double HandleLeftX = 0,
		bool Focused = false,
		MapPropertyLine[]? Properties = null);

	internal sealed record MapPropertyLine(string Text, double X, double Y, double Width);

	/// <summary>
	/// The items that are selected, by the numbers of the map they were sent with.
	/// </summary>
	internal sealed record SelectMessage(string Type, int[] Ids);

	/// <summary>
	/// Where the view scrolls to.
	/// </summary>
	internal sealed record ScrollToMessage(string Type, double X, double Y);

	/// <summary>
	/// The node the view scrolls to. It goes to the middle of the view when it is centered, and no
	/// further than it must otherwise.
	/// </summary>
	internal sealed record ScrollToNodeMessage(string Type, int Id, bool Center = false);

	/// <summary>
	/// The node that has the focus of the keyboard, by the number of the map it was sent with. A
	/// show-more row is no item and takes the focus this way; an id below zero leaves it nowhere.
	/// </summary>
	internal sealed record FocusMessage(string Type, int Id);

	/// <summary>
	/// The icons the map draws, by the key the nodes name them with.
	/// </summary>
	internal sealed record IconsMessage(string Type, Dictionary<string, string> Items);

	/// <summary>
	/// The node whose name is edited in place, with the text it starts from. An id below zero ends the edit.
	/// </summary>
	internal sealed record RenameMessage(string Type, int Id, string? Text, int Select);

	/// <summary>
	/// The colors the map is drawn in from now on.
	/// </summary>
	internal sealed record ThemeMessage(string Type, MindMapPalette Theme);

	/// <summary>
	/// The zoom the map is drawn at from now on, in percent.
	/// </summary>
	internal sealed record ZoomMessage(string Type, double Percent);

	/// <summary>
	/// Asks the page for a picture of the whole map, which it sends back under the same number.
	/// </summary>
	internal sealed record ExportImageMessage(string Type, int Id);

	[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
	[JsonSerializable(typeof(MapMessage))]
	[JsonSerializable(typeof(SelectMessage))]
	[JsonSerializable(typeof(ScrollToMessage))]
	[JsonSerializable(typeof(ScrollToNodeMessage))]
	[JsonSerializable(typeof(FocusMessage))]
	[JsonSerializable(typeof(IconsMessage))]
	[JsonSerializable(typeof(RenameMessage))]
	[JsonSerializable(typeof(ThemeMessage))]
	[JsonSerializable(typeof(ZoomMessage))]
	[JsonSerializable(typeof(ExportImageMessage))]
	internal partial class WebViewMessageContext : JsonSerializerContext
	{
	}
}
