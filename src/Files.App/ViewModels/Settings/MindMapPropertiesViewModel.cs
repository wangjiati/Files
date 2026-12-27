// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.Windows.Input;

namespace Files.App.ViewModels.Settings
{
	public sealed partial class MindMapPropertyItem : ObservableObject
	{
		private readonly MindMapPropertiesViewModel owner;
		private int positionIndex;

		public MindMapPropertyItem(MindMapPropertiesViewModel owner, string id, string displayName, MindMapPropertyItem? group = null)
		{
			this.owner = owner;
			Id = id;
			DisplayName = displayName;
			Group = group;
			ActivateCommand = new RelayCommand(() => owner.Activate(this));
		}

		public string Id { get; }
		public string DisplayName { get; }
		public string Tooltip => Id == DisplayName ? Id : $"{DisplayName}\n{Id}";
		public MindMapPropertyItem? Group { get; }
		public bool IsGroup => Group is null;
		public bool IsProperty => Group is not null;
		public List<MindMapPropertyItem> Properties { get; } = [];
		public ICommand ActivateCommand { get; }
		public string PositionAutomationId => $"Position.{Id}";
		public string[] Positions => owner.PropertyPositions;

		[ObservableProperty]
		public partial bool IsChecked { get; set; }

		[ObservableProperty]
		[NotifyPropertyChangedFor(nameof(ExpandGlyphAngle))]
		public partial bool IsExpanded { get; set; }

		public double ExpandGlyphAngle => IsExpanded ? 90 : 0;

		public int PositionIndex
		{
			get => positionIndex;
			set
			{
				if (value >= 0 && value < Positions.Length && SetProperty(ref positionIndex, value) && IsChecked)
					owner.Save();
			}
		}

		public MindMapPropertyChoice Choice
			=> new(Id, MindMapToolbar.ValueAt<MindMapPropertyPosition>(MindMapToolbar.PropertyPositionChoices, PositionIndex - 1));

		public override string ToString() => DisplayName;
	}

	public sealed partial class MindMapPropertiesViewModel : ObservableObject
	{
		private readonly List<MindMapPropertyItem> groups = [];
		private readonly string? path;
		internal ILayoutSettingsService Settings { get; }

		public MindMapPropertiesViewModel(ILayoutSettingsService settings, string? path)
		{
			Settings = settings;
			this.path = path;
			PropertyPositions = [Strings.MindMapPropertyFollowDefault.GetLocalizedResource(), .. DefaultPositions];
		}

		public string[] DefaultPositions { get; } = MindMapToolbar.PropertyPositionChoices.Select(key => key.GetLocalizedResource()).ToArray();
		public string[] PropertyPositions { get; }

		public int DefaultPositionIndex
		{
			get => (int)Settings.MindMapPropertyPosition;
			set
			{
				if (MindMapToolbar.ValueAt<MindMapPropertyPosition>(MindMapToolbar.PropertyPositionChoices, value) is { } position &&
					position != Settings.MindMapPropertyPosition)
				{
					Settings.MindMapPropertyPosition = position;
				}
			}
		}

		[ObservableProperty]
		public partial string SearchQuery { get; set; } = string.Empty;

		[ObservableProperty]
		public partial bool SelectedOnly { get; set; }

		[ObservableProperty]
		public partial bool LoadFailed { get; private set; }

		public ObservableCollection<MindMapPropertyItem> Selected { get; } = [];
		public ObservableCollection<MindMapPropertyItem> Items { get; } = [];
		public string SelectionLabel => string.Format(Strings.MindMapPropertySelection.GetLocalizedResource(), Selected.Count);
		public bool HasSelection => Selected.Count > 0;
		public bool NoMatches => !LoadFailed && Items.Count == 0;

		internal async Task LoadAsync()
		{
			var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			try
			{
				var catalog = await ShellPropertyCatalog.GetAllAsync(path);
				foreach (var info in catalog.Values)
					names.TryAdd(info.Name, info.DisplayName);

				LoadFailed = names.Count == 0;
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not load mind map property definitions.");
				LoadFailed = true;
			}

			// Keep choices from other locations even if this folder doesn't expose them.
			var choices = MindMapPropertySettings.Decode(Settings.MindMapProperties);
			foreach (var choice in choices)
				names.TryAdd(choice.Id, choice.Id);

			var duplicates = names.Values.GroupBy(name => name, StringComparer.CurrentCultureIgnoreCase)
				.Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
			var items = new Dictionary<string, MindMapPropertyItem>(StringComparer.OrdinalIgnoreCase);
			foreach (var section in names.GroupBy(pair => DetailsLayoutColumnGroups.GetGroup(pair.Key)).OrderBy(group => DetailsLayoutColumnGroups.GetOrder(group.Key)))
			{
				var group = new MindMapPropertyItem(this, section.Key, DetailsLayoutColumnGroups.GetDisplayName(section.Key));
				foreach (var (id, name) in section.OrderBy(pair => pair.Value, StringComparer.CurrentCultureIgnoreCase).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
				{
					var item = new MindMapPropertyItem(this, id, duplicates.Contains(name) ? $"{name} ({id})" : name, group);
					group.Properties.Add(item);
					items.Add(id, item);
				}

				groups.Add(group);
			}

			foreach (var choice in choices)
			{
				var item = items[choice.Id];
				item.PositionIndex = choice.Position is { } position ? (int)position + 1 : 0;
				item.IsChecked = true;
				Selected.Add(item);
			}

			if (groups.Count > 0)
				groups[0].IsExpanded = true;

			Filter();
			NotifySelectionChanged();
		}

		partial void OnSearchQueryChanged(string value) => Filter(expandMatches: true);
		partial void OnSelectedOnlyChanged(bool value) => Filter(expandMatches: true);

		private void Filter(bool expandMatches = false)
		{
			var query = SearchQuery.Trim();
			var visible = new List<MindMapPropertyItem>();
			foreach (var group in groups)
			{
				var matches = group.Properties.Where(item =>
					(!SelectedOnly || item.IsChecked) &&
					(item.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
						item.Id.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
				if (matches.Count == 0)
					continue;

				if (expandMatches && (query.Length > 0 || SelectedOnly))
					group.IsExpanded = true;

				visible.Add(group);
				if (group.IsExpanded)
					visible.AddRange(matches);
			}

			// Keep the focused group header and the scroll position when expanding or filtering.
			var keep = visible.ToHashSet();
			for (var i = Items.Count - 1; i >= 0; i--)
			{
				if (!keep.Contains(Items[i]))
					Items.RemoveAt(i);
			}

			for (var i = 0; i < visible.Count; i++)
			{
				if (i >= Items.Count || Items[i] != visible[i])
					Items.Insert(i, visible[i]);
			}

			OnPropertyChanged(nameof(NoMatches));
		}

		public void Activate(MindMapPropertyItem item)
		{
			if (item.IsGroup)
			{
				item.IsExpanded = !item.IsExpanded;
				Filter();
				return;
			}

			item.IsChecked = !item.IsChecked;
			if (item.IsChecked)
			{
				Selected.Add(item);
			}
			else
			{
				Selected.Remove(item);
				item.PositionIndex = 0;
			}

			SelectionChanged();
		}

		[RelayCommand]
		private void ClearSelection()
		{
			foreach (var item in Selected)
			{
				item.IsChecked = false;
				item.PositionIndex = 0;
			}

			Selected.Clear();
			SelectionChanged();
		}

		private void SelectionChanged()
		{
			Save();
			NotifySelectionChanged();
			if (SelectedOnly)
				Filter();
		}

		private void NotifySelectionChanged()
		{
			OnPropertyChanged(nameof(SelectionLabel));
			OnPropertyChanged(nameof(HasSelection));
		}

		public void Move(MindMapPropertyItem item, int offset)
		{
			var index = Selected.IndexOf(item);
			if (index < 0 || index + offset < 0 || index + offset >= Selected.Count)
				return;

			Selected.Move(index, index + offset);
			Save();
		}

		internal void Save()
		{
			var encoded = MindMapPropertySettings.Encode(Selected.Select(item => item.Choice));
			if (!encoded.SequenceEqual(Settings.MindMapProperties ?? []))
				Settings.MindMapProperties = encoded;
		}
	}
}
