// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapThemeTests
	{
		private static readonly MindMapThemePreset[] Presets =
		[
			MindMapThemePreset.Classic,
			MindMapThemePreset.Forest,
			MindMapThemePreset.Amber,
			MindMapThemePreset.Graphite,
			MindMapThemePreset.Violet,
		];

		// The colors of the app are used for the preset that follows it
		[TestMethod]
		public void Resolve_System_HasNoPaletteOfItsOwn()
		{
			Assert.IsNull(MindMapThemes.Resolve(MindMapThemePreset.System, isDark: false));
			Assert.IsNull(MindMapThemes.Resolve(MindMapThemePreset.System, isDark: true));
		}

		// Every preset has a palette for a light and for a dark app, and the two differ
		[TestMethod]
		public void Resolve_EveryPreset_HasALightAndADarkPalette()
		{
			foreach (var preset in Presets)
			{
				var light = MindMapThemes.Resolve(preset, isDark: false);
				var dark = MindMapThemes.Resolve(preset, isDark: true);

				Assert.IsNotNull(light, $"{preset} has no light palette");
				Assert.IsNotNull(dark, $"{preset} has no dark palette");
				Assert.AreNotEqual(light!.Background, dark!.Background, $"{preset} is the same in light and dark");
				Assert.AreNotEqual(light.Text, dark.Text, $"{preset} writes the same text in light and dark");
			}
		}

		// A palette names every colour the page draws with, and one colour per top-level branch
		[TestMethod]
		public void Resolve_EveryPalette_IsComplete()
		{
			foreach (var preset in Presets)
			{
				var palette = MindMapThemes.Resolve(preset, isDark: false)!;

				Assert.AreEqual(8, palette.Branches.Length, $"{preset} does not colour eight branches");
				Assert.IsTrue(palette.Branches.All(branch => branch.StartsWith('#') && branch.Length == 7));

				var colors = new[]
				{
					palette.Background, palette.Card, palette.CardStroke, palette.Text, palette.Root, palette.RootText,
					palette.Connector, palette.Chip, palette.ChipStroke, palette.ChipText, palette.Handle,
					palette.HandleStroke, palette.Selection,
				};

				Assert.IsTrue(colors.All(color => !string.IsNullOrEmpty(color)), $"{preset} leaves a colour out");
			}
		}

		// The presets are not the same palette under different names
		[TestMethod]
		public void Resolve_Presets_AreDifferentPalettes()
		{
			var backgrounds = Presets
				.Select(preset => MindMapThemes.Resolve(preset, isDark: false)!.Background)
				.ToList();

			Assert.AreEqual(backgrounds.Count, backgrounds.Distinct(StringComparer.Ordinal).Count());
		}

		// The limits of the style settings are the ones the settings service clamps to
		[TestMethod]
		public void Style_HasLimitsForEverySetting()
		{
			Assert.IsTrue(MindMapStyle.MinMaxNodeWidth < MindMapStyle.DefaultMaxNodeWidth);
			Assert.IsTrue(MindMapStyle.DefaultMaxNodeWidth < MindMapStyle.MaxMaxNodeWidth);
			Assert.IsTrue(MindMapStyle.MinCornerRadius <= MindMapStyle.DefaultCornerRadius);
			Assert.IsTrue(MindMapStyle.DefaultCornerRadius <= MindMapStyle.MaxCornerRadius);
			Assert.IsTrue(MindMapStyle.MinConnectorWidth <= MindMapStyle.DefaultConnectorWidth);
			Assert.IsTrue(MindMapStyle.DefaultConnectorWidth <= MindMapStyle.MaxConnectorWidth);
			Assert.IsTrue(MindMapStyle.MinBorderWidth <= MindMapStyle.DefaultBorderWidth);
			Assert.IsTrue(MindMapStyle.DefaultBorderWidth <= MindMapStyle.MaxBorderWidth);
		}
	}
}
