// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class LayoutMindMapAction : ToggleLayoutAction
	{
		protected override LayoutTypes LayoutType
			=> LayoutTypes.MindMap;

		public override string Label
			=> Strings.MindMap.GetLocalizedResource();

		public override string Description
			=> Strings.LayoutMindMapDescription.GetLocalizedResource();

		public override RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.IconLayout.MindMap");

		// Ctrl+Shift+1 through 6 are taken by the other layout commands
		public override HotKey HotKey
			=> new(Keys.Number7, KeyModifiers.CtrlShift);
	}
}
