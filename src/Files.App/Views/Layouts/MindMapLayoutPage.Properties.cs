// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.UI.Text;

namespace Files.App.Views.Layouts
{
	public sealed partial class MindMapLayoutPage
	{
		private IReadOnlyList<MindMapPropertyChoice> propertyChoices = [];
		private IReadOnlyDictionary<string, ShellPropertyColumnInfo>? propertyCatalog;
		private string[] shellPropertyIds = [];
		private ListedItem[] propertyItems = [];
		private CancellationTokenSource? propertyCancellation;
		private Task propertyLoad = Task.CompletedTask;

		// A refreshed listing can replace items without changing their paths or their order.
		private bool RefreshPropertyItems(MindMapTree tree, MindMapNode folder, IReadOnlyList<ListedItem> items)
		{
			if (propertyChoices.Count == 0 || folder.Children is not { } children || children.Count != items.Count)
				return tree.RefreshChildren(folder, items);

			var replacements = new Dictionary<ListedItem, ListedItem>(ReferenceEqualityComparer.Instance);
			foreach (var (child, item) in children.Zip(items))
			{
				if (ReferenceEquals(child.Item, item))
					continue;
				if (child.Path != item.ItemPath || child.IsFolder != item.IsFolder)
					return tree.RefreshChildren(folder, items);

				replacements[child.Item] = item;
			}

			if (replacements.Count == 0)
				return false;

			foreach (var (previous, current) in replacements)
			{
				current.TranslatedName ??= previous.TranslatedName;
				current.AiSummary ??= previous.AiSummary;
			}

			tree.RefreshChildren(folder, items, takeItems: true);
			if (Selection.Any(replacements.ContainsKey))
				SetSelection(Selection.Select(item => replacements.GetValueOrDefault(item, item)).ToArray());

			return true;
		}

		private void ReadPropertySettings()
		{
			propertyChoices = MindMapPropertySettings.Supports(LayoutSettingsService.MindMapStructure)
				? MindMapPropertySettings.Decode(LayoutSettingsService.MindMapProperties)
				: [];

			var ids = propertyChoices.Select(choice => choice.Id).Where(MindMapPropertyValues.NeedsLoad).Order().ToArray();
			if (!ids.SequenceEqual(shellPropertyIds) || propertyChoices.Count == 0)
				StopPropertyLoads();

			shellPropertyIds = ids;
		}

		private void StopPropertyLoads()
		{
			propertyCancellation?.Cancel();
			propertyCancellation?.Dispose();
			propertyCancellation = null;
			propertyItems = [];
			propertyLoad = Task.CompletedTask;
		}

		private void QueuePropertyLoads(ListedItem[] items, MindMapLayoutResult layout)
		{
			if (propertyChoices.Count == 0 || !isNavigatedTo || propertyItems.SequenceEqual<ListedItem>(items, ReferenceEqualityComparer.Instance))
				return;

			StopPropertyLoads();
			propertyItems = items;
			propertyCancellation = new();
			propertyLoad = LogFailureAsync(LoadPropertiesAsync(layout, propertyCancellation.Token));
		}

		private async Task LoadPropertiesAsync(MindMapLayoutResult layout, CancellationToken token)
		{
			// Leave the drawing callback before starting shell work.
			await Task.Yield();
			token.ThrowIfCancellationRequested();

			if (propertyCatalog is null)
			{
				var catalog = await ShellPropertyCatalog.GetAllAsync(ParentShellPageInstance?.ShellViewModel?.WorkingDirectory);
				token.ThrowIfCancellationRequested();
				propertyCatalog = catalog;
				aiDirty = true;
				StartAiRedrawTimer();
			}

			if (shellPropertyIds.Length == 0)
				return;

			var scale = LayoutSettingsService.MindMapZoomPercent / 100;
			var right = viewOffset.X + viewSize.Width / scale;
			var bottom = viewOffset.Y + viewSize.Height / scale;
			var items = layout.Nodes
				.Where(place => !place.Node.IsMore && !string.IsNullOrEmpty(place.Node.Item.ItemPath))
				.OrderByDescending(place => place.X < right && place.Y < bottom &&
					place.X + place.Width > viewOffset.X && place.Y + place.Height > viewOffset.Y)
				.Select(place => place.Node.Item)
				.Distinct<ListedItem>(ReferenceEqualityComparer.Instance);

			// Bound the number of shell jobs and read only the fields missing from each item.
			foreach (var batch in items.Chunk(64))
			{
				token.ThrowIfCancellationRequested();
				var missing = batch.Select(item => (Item: item, Ids: shellPropertyIds
					.Where(id => item.ShellPropertyValues?.ContainsKey(id) != true).ToArray()));
				foreach (var group in missing.Where(entry => entry.Ids.Length != 0).GroupBy(entry => string.Join('|', entry.Ids)))
				{
					token.ThrowIfCancellationRequested();
					await ShellPropertyValueLoader.LoadAsync(group.Select(entry => entry.Item).ToArray(), group.First().Ids, token);
				}
			}
		}

		internal async Task<bool> EnsurePropertiesLoadedAsync()
		{
			var session = generation;
			while (isNavigatedTo && session == generation)
			{
				var pending = propertyLoad;
				await pending;
				if (session != generation || !isNavigatedTo)
					break;
				if (pending != propertyLoad)
					continue;

				if (propertyChoices.Count > 0)
					RenderMap();

				return true;
			}

			return false;
		}

		internal IReadOnlyList<string> GetPropertyTexts(MindMapNode node)
			=> sentMessage is { } map && node.Index >= 0 && node.Index < map.Nodes.Length &&
				map.Nodes[node.Index].Properties is { } lines ? lines.Select(line => line.Text).ToArray() : [];

		private MindMapPropertyLayout?[]? MeasureProperties(MindMapTree tree, MindMapGrowthDirection growth, MindMapZoomMetrics metrics)
		{
			if (propertyChoices.Count == 0)
				return null;

			var layouts = new MindMapPropertyLayout?[tree.Visible.Count];
			var position = LayoutSettingsService.MindMapPropertyPosition;
			var labels = propertyChoices.Select(choice => DetailsLayoutColumnDefaults.GetDisplayName(choice.Id, propertyCatalog)).ToArray();
			var fields = new List<MindMapPropertyField>(propertyChoices.Count);
			foreach (var node in tree.Visible)
			{
				if (node.IsMore)
					continue;

				fields.Clear();
				for (var i = 0; i < propertyChoices.Count; i++)
				{
					var choice = propertyChoices[i];
					var value = MindMapPropertyValues.GetText(node.Item, choice.Id);
					if (string.IsNullOrWhiteSpace(value) || (choice.Id == DetailsLayoutColumnIds.Name && value == node.Name))
						continue;

					var text = $"{labels[i]}  {value.Trim().ReplaceLineEndings(" ")}";
					var width = MeasureName(text, FontWeights.Normal, metrics.FontSize - 2) + 2;
					fields.Add(new(text, choice.Position ?? position, width));
				}

				if (fields.Count == 0)
					continue;

				var padding = HorizontalPadding(node, growth);
				var nameHeight = MindMapAiLines.NodeHeight(metrics, MindMapAiLines.LineCount(node.Item, node.IsMore));
				layouts[node.Index] = MindMapPropertyLayout.Arrange(fields, NaturalWidth(node, growth) - padding,
					nameHeight, metrics.MaxColumnWidth - padding, metrics);
			}

			return layouts;
		}

		private double HorizontalPadding(MindMapNode node, MindMapGrowthDirection growth)
			=> 20 + 14 + (HasRightHandle(node, growth) ? 22 : 0) + (HasLeftHandle(node, growth) ? 22 + 14 : 0);
	}
}
