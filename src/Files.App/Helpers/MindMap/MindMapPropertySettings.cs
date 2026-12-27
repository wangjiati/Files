// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Helpers
{
	public enum MindMapPropertyPosition
	{
		Bottom,
		Top,
		Left,
		Right,
	}

	public sealed record MindMapPropertyChoice(string Id, MindMapPropertyPosition? Position = null);

	public static class MindMapPropertySettings
	{
		public static bool Supports(MindMapStructure structure)
			=> structure is MindMapStructure.MindMap or MindMapStructure.Tree or MindMapStructure.Bracket;

		// A bare property id follows the default position. An optional suffix overrides it.
		public static IReadOnlyList<MindMapPropertyChoice> Decode(IEnumerable<string>? entries)
		{
			if (entries is null)
				return [];

			var choices = new List<MindMapPropertyChoice>();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			foreach (var entry in entries)
			{
				if (string.IsNullOrWhiteSpace(entry))
					continue;

				var separator = entry.IndexOf('|');
				var id = (separator < 0 ? entry : entry[..separator]).Trim();
				if (id.Length == 0 || !seen.Add(id))
					continue;

				MindMapPropertyPosition? position = separator < 0 ? null : entry[(separator + 1)..] switch
				{
					"Bottom" => MindMapPropertyPosition.Bottom,
					"Top" => MindMapPropertyPosition.Top,
					"Left" => MindMapPropertyPosition.Left,
					"Right" => MindMapPropertyPosition.Right,
					_ => null,
				};

				choices.Add(new(id, position));
			}

			return choices;
		}

		public static List<string> Encode(IEnumerable<MindMapPropertyChoice> choices)
			=> choices.Select(choice => choice.Position is { } position ? $"{choice.Id}|{position}" : choice.Id).ToList();
	}
}
