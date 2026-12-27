// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Files.App.Views.Layouts;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapSvgExporterTests
	{
		private static MindMapPalette Palette => MindMapThemes.Resolve(MindMapThemePreset.Classic, isDark: false)!;

		private static MapMetrics Metrics => new(14, 16, 28, 32);

		private static MapStyle Style => new(4, 1.5, 1);

		// A root and one child, joined by a curve
		private static MapNode RootNode() => new(
			0, -1, 24, 26, 100, 28, 40, 1, "Root", true, true, false, false, false,
			false, false, false, Palette.Root, Palette.CardStroke, Palette.RootText, "folder",
			false, 34, 32, 57, 26, 60, 28, 0, 0);

		private static MapNode ChildNode() => new(
			1, 0, 180, 58, 100, 28, 72, 2, "A & B", true, false, false, true, false,
			false, false, false, Palette.Card, Palette.CardStroke, Palette.Text, "folder",
			false, 190, 64, 213, 58, 40, 28, 248, 61);

		private static MapMessage Map(MapNode[] nodes, MapEdge[] edges)
			=> new("map", 400, 200, 100, Metrics, Style, "Segoe UI", Palette, nodes, edges);

		[TestMethod]
		public void Export_WritesTheMapAsAnSvgDocument()
		{
			var map = Map([RootNode(), ChildNode()], [new MapEdge("curve", Palette.Connector, [124, 40, 180, 72])]);
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), node => node.Name);

			StringAssert.StartsWith(svg, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
			StringAssert.Contains(svg, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"200\"");
			StringAssert.Contains(svg, $"<rect width=\"100%\" height=\"100%\" fill=\"{Palette.Background}\" />");
			StringAssert.EndsWith(svg, "</svg>\n");

			// The line, the card of a node and its name
			StringAssert.Contains(svg, $"<path stroke=\"{Palette.Connector}\"");
			StringAssert.Contains(svg, $"fill=\"{Palette.Root}\"");
			StringAssert.Contains(svg, "Root</text>");
		}

		[TestMethod]
		public void Export_EscapesTheCharactersOfANameThatXmlReserves()
		{
			var map = Map([ChildNode()], []);
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), node => node.Name);

			StringAssert.Contains(svg, "A &amp; B</text>");
			Assert.IsFalse(svg.Contains("A & B</text>"));
		}

		[TestMethod]
		public void Export_DrawsTheNameTheCallerGivesIt()
		{
			var map = Map([RootNode()], []);
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), _ => "cut off…");

			StringAssert.Contains(svg, "cut off…</text>");
			Assert.IsFalse(svg.Contains(">Root</text>"));
		}

		// An upright card writes its name one character below the other, centred in its column
		[TestMethod]
		public void Export_WritesAnUprightNameOneCharacterPerLine()
		{
			var upright = RootNode() with
			{
				Name = "abc",
				Upright = true,
				IconX = 66,
				IconY = 34,
				NameX = 28,
				NameY = 56,
				NameW = 92,
				NameH = 54,
			};

			var svg = MindMapSvgExporter.Export(Map([upright], []), new Dictionary<string, string>(), node => node.Name);
			var lines = svg.Split('\n').Where(line => line.Contains("<text")).ToList();

			Assert.AreEqual(3, lines.Count);
			Assert.IsTrue(lines.All(line => line.Contains("text-anchor=\"middle\"")));
			Assert.IsTrue(lines[0].Contains(">a</text>"));
			Assert.IsTrue(lines[1].Contains(">b</text>"));
			Assert.IsTrue(lines[2].Contains(">c</text>"));

			// The first character stands half a line below the top of the column
			Assert.IsTrue(lines[0].Contains("y=\"65\""));
		}

		// A brace is drawn with rounded turns, not with straight corners
		[TestMethod]
		public void Export_DrawsABraceWithRoundedTurns()
		{
			var brace = new MapEdge("brace", Palette.Connector, [172, 40, 104, 130]);
			var svg = MindMapSvgExporter.Export(Map([RootNode()], [brace]), new Dictionary<string, string>(), node => node.Name);

			var path = svg.Split('\n').Single(line => line.Contains("<path stroke="));

			StringAssert.Contains(path, " Q ");
			StringAssert.Contains(path, " C ");
			StringAssert.Contains(path, "M 180 40");
		}

		// A group of one child has no height to span: the brace is a line from the tip to the child
		[TestMethod]
		public void Export_DrawsALineForABraceThatSpansNothing()
		{
			var brace = new MapEdge("brace", Palette.Connector, [172, 40, 40, 130]);
			var svg = MindMapSvgExporter.Export(Map([RootNode()], [brace]), new Dictionary<string, string>(), node => node.Name);

			var path = svg.Split('\n').Single(line => line.Contains("<path stroke="));

			StringAssert.Contains(path, "M 130 40 L 180 40");
			Assert.IsFalse(path.Contains(" Q "));
		}

		// A polyline is drawn through its points
		[TestMethod]
		public void Export_DrawsAPolylineThroughItsPoints()
		{
			var line = new MapEdge("polyline", Palette.Connector, [190, 52, 190, 80, 132, 80]);
			var svg = MindMapSvgExporter.Export(Map([RootNode()], [line]), new Dictionary<string, string>(), node => node.Name);

			var path = svg.Split('\n').Single(l => l.Contains("<path stroke="));

			StringAssert.Contains(path, "M 190 52 L 190 80 L 132 80");
		}

		// The axis of a timeline is a line like any other
		[TestMethod]
		public void Export_DrawsAnAxisAsAPolyline()
		{
			var axis = new MapEdge("axis", Palette.Connector, [0, 10, 100, 10]);
			var svg = MindMapSvgExporter.Export(Map([RootNode()], [axis]), new Dictionary<string, string>(), node => node.Name);

			var path = svg.Split('\n').Single(l => l.Contains("<path stroke="));

			StringAssert.Contains(path, "d=\"M 0 10 L 100 10\"");
		}

		// The times of a timeline: each in the middle of its box, in the font of the map two pixels smaller
		// and fainter, and aligned to the right where its box ends at the axis
		[TestMethod]
		public void Export_WritesTheTimeLabels()
		{
			var labels = new[]
			{
				new MapLabel(10, 20, 40, 16, "12-19 10:00", false),
				new MapLabel(60, 20, 40, 16, "12-18 09:00", true),
			};

			var map = Map([RootNode()], []) with { Labels = labels };
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), node => node.Name);

			StringAssert.Contains(svg, "x=\"10\" y=\"28\"");
			StringAssert.Contains(svg, $"font-family=\"Segoe UI\" font-size=\"12\" font-weight=\"400\" fill=\"{Palette.Text}\" fill-opacity=\"0.7\" dominant-baseline=\"middle\">12-19 10:00</text>");
			StringAssert.Contains(svg, $"x=\"100\" y=\"28\" font-family=\"Segoe UI\" font-size=\"12\" font-weight=\"400\" fill=\"{Palette.Text}\" fill-opacity=\"0.7\" text-anchor=\"end\" dominant-baseline=\"middle\">12-18 09:00</text>");
		}

		// The lines below the name of a card that shows them: the translation in the font of the
		// translations and the summary smaller and fainter
		[TestMethod]
		public void Export_WritesTheTranslationInItsOwnFontAndTheSummarySmallerAndFainter()
		{
			var node = RootNode() with
			{
				H = 64,
				Translation = "译文",
				TranslationY = 32,
				Summary = "摘要",
				SummaryY = 50,
			};

			var map = Map([node], []) with { TranslationFont = "FangSong, 仿宋" };
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), n => n.Name);

			StringAssert.Contains(svg, "font-family=\"FangSong, 仿宋\" font-size=\"14\" font-weight=\"400\"");
			StringAssert.Contains(svg, "font-size=\"12\"");
			StringAssert.Contains(svg, "fill-opacity=\"0.7\"");
			StringAssert.Contains(svg, "y=\"33\"");
			StringAssert.Contains(svg, "y=\"51\"");
			StringAssert.Contains(svg, ">译文<");
			StringAssert.Contains(svg, ">摘要<");

			// A card of several lines writes its name on its first line, not in the middle of the card
			var name = svg.Split('\n').Single(line => line.Contains(">Root</text>"));

			StringAssert.Contains(name, "y=\"41\"");
			Assert.IsFalse(name.Contains("y=\"59\""));
		}

		[TestMethod]
		public void Export_UsesShiftedNameAndIndividualPropertyPositionsAndWidths()
		{
			var node = RootNode() with
			{
				W = 280,
				H = 64,
				NameY = 44,
				Summary = "摘要",
				SummaryY = 76,
				Properties =
				[
					new("Size 0 B", 145, 58, 60),
					new("Author <A & B>", 34, 40, 260),
				],
			};

			var svg = MindMapSvgExporter.Export(Map([node], []), new Dictionary<string, string>(), n => n.Name,
				fitProperty: line => line.Width == 60 ? "Size…" : line.Text);
			var texts = svg.Split('\n').Where(line => line.Contains("<text")).ToList();

			Assert.AreEqual(4, texts.Count);
			StringAssert.Contains(texts[0], "x=\"57\" y=\"59\"");
			StringAssert.Contains(texts[1], "y=\"77\"");
			StringAssert.Contains(texts[2], "x=\"145\" y=\"59\"");
			StringAssert.Contains(texts[2], "font-size=\"12\"");
			StringAssert.Contains(texts[2], ">Size…</text>");
			StringAssert.Contains(texts[3], "x=\"34\" y=\"41\"");
			StringAssert.Contains(texts[3], ">Author &lt;A &amp; B&gt;</text>");
		}

		// An upright card writes its name one character below the other and nothing below that
		[TestMethod]
		public void Export_LeavesOutTheLinesOfAnUprightCard()
		{
			var node = RootNode() with
			{
				H = 64,
				Upright = true,
				Translation = "译文",
				TranslationY = 32,
				Summary = "摘要",
				SummaryY = 50,
			};

			var map = Map([node], []) with { TranslationFont = "FangSong, 仿宋" };
			var svg = MindMapSvgExporter.Export(map, new Dictionary<string, string>(), n => n.Name);

			Assert.IsFalse(svg.Contains("译文"));
		}

		// A card that shows a summary without a translation has two lines: the summary lies on the second,
		// where the translation would be, and the name stays on the first instead of the middle of the card
		[TestMethod]
		public void Export_WritesASummaryWithoutATranslationOnTheSecondLine()
		{
			var node = RootNode() with
			{
				Y = 0,
				H = 46,
				Cy = 23,
				IconY = 6,
				NameY = 0,
				NameH = 46,
				Summary = "摘要",
				SummaryY = 32,
			};

			var svg = MindMapSvgExporter.Export(Map([node], []), new Dictionary<string, string>(), n => n.Name);
			var texts = svg.Split('\n').Where(line => line.Contains("<text")).ToList();

			// The name and the summary alone: no translation is written
			Assert.AreEqual(2, texts.Count);
			StringAssert.Contains(texts[0], "y=\"15\"");
			StringAssert.Contains(texts[1], "y=\"33\"");
			StringAssert.Contains(texts[1], ">摘要<");
		}

		// A handle on the left edge of a card: the same round box, with a chevron that points left at
		// a folded folder. Its middle lies at (21, 72), where the chevron starts and ends
		[TestMethod]
		public void Export_DrawsALeftHandleWithAChevronThatPointsLeft()
		{
			var node = ChildNode() with
			{
				Handle = false,
				HandleLeft = true,
				HandleLeftX = 10,
				Expanded = false,
			};

			var svg = MindMapSvgExporter.Export(Map([node], []), new Dictionary<string, string>(), node => node.Name);

			StringAssert.Contains(svg, "x=\"10.5\" y=\"61.5\" width=\"21\" height=\"21\" rx=\"11\"");
			StringAssert.Contains(svg, "M 23 68 L 18.5 72 L 23 76");

			// No handle is drawn at the right edge with it
			Assert.AreEqual(1, svg.Split('\n').Count(line => line.Contains("rx=\"11\"")));
		}

		// The root of a map that grows both ways has a handle on each edge of its card: both are drawn
		[TestMethod]
		public void Export_DrawsBothHandlesOfANode()
		{
			var node = ChildNode() with
			{
				HandleLeft = true,
				HandleLeftX = 190,
			};

			var svg = MindMapSvgExporter.Export(Map([node], []), new Dictionary<string, string>(), node => node.Name);

			StringAssert.Contains(svg, "x=\"190.5\" y=\"61.5\" width=\"21\" height=\"21\" rx=\"11\"");
			StringAssert.Contains(svg, "x=\"248.5\" y=\"61.5\" width=\"21\" height=\"21\" rx=\"11\"");

			// The left one points left at the folded folder, the right one right
			StringAssert.Contains(svg, "M 203 68 L 198.5 72 L 203 76");
			StringAssert.Contains(svg, "M 257 68 L 261.5 72 L 257 76");
		}
	}
}
