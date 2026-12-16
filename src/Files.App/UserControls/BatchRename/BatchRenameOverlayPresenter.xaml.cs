// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using Files.App.Controls;
using Files.App.Utils.Rename;
using Files.App.ViewModels.Dialogs;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.IO;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Files.App.UserControls
{
	/// <summary>
	/// Hosts the batch rename experience as an overlay on top of the main page: the rule panel, the
	/// grouped preview list with inline editing, presets and the apply flow.
	/// </summary>
	/// <remarks>
	/// The overlay owns none of the rename logic; it drives <see cref="BatchRenameViewModel"/> and
	/// forwards every row edit back through it so counts and the apply gate stay consistent. While
	/// <see cref="IsOpen"/> is true, MainPage suppresses its global hotkey dispatch (including the
	/// Ctrl+H "show hidden items" accelerator), and this control handles Ctrl+H, Esc, F2 and Enter itself.
	/// </remarks>
	public sealed partial class BatchRenameOverlayPresenter : UserControl, INotifyPropertyChanged
	{
		/// <summary>Pattern filled in by the numbering preset button.</summary>
		private const string NumberingPattern = "Photos_${padding=3;start=1}";

		/// <summary>Pattern filled in by the date preset button.</summary>
		private const string DatePattern = "$YYYY-$MM-$DD_${padding=3}";

		private const string CounterVariable = "${padding=3;start=1}";
		private const string DateVariable = "$YYYY-$MM-$DD";
		private const string FolderVariable = "${folder}";

		/// <summary>Fraction of the window client area the dialog targets.</summary>
		private const double DialogSizeRatio = 0.85;

		/// <summary>Smallest dialog size that keeps the rule panel and the preview readable.</summary>
		private const double DialogMinWidth = 720;

		/// <summary>Smallest dialog size that keeps the rule panel and the preview readable.</summary>
		private const double DialogMinHeight = 480;

		/// <summary>Smallest width the rules panel can be resized to.</summary>
		private const double RulePanelMinWidth = 280;

		/// <summary>Smallest width the preview keeps when the rules panel grows.</summary>
		private const double PreviewMinWidth = 320;

		public static BatchRenameOverlayPresenter? Instance { get; private set; }

		public static bool TryOpen(IShellPage shellPage, IReadOnlyList<ListedItem> selectedItems)
		{
			var presenter = Instance;
			if (presenter is null &&
				MainWindow.Instance.Content is Frame { Content: Files.App.Views.MainPage mainPage })
			{
				presenter = mainPage.EnsureBatchRenameOverlay();
			}

			if (presenter is null)
				return false;

			presenter.Open(shellPage, selectedItems);
			return true;
		}

		public bool IsOpen { get; private set; }

		public event PropertyChangedEventHandler? PropertyChanged;

		private BatchRenameViewModel? vm;
		private IShellPage? shellPage;
		private string rootPath = string.Empty;
		private RenamePresetStore presetStore = null!;
		private List<RenamePreset> presets = [];
		private List<BatchRenameRowViewModel> wrappers = [];
		private Dictionary<RenamePreviewRow, BatchRenameRowViewModel> wrapperByRow = new();
		private IReadOnlyList<RenamePreviewRow> lastRebuiltRows = [];
		private BatchRenameRowViewModel? editingRow;
		private Progress<string>? applyProgress;
		private UiRenameExecutor? executor;
		private bool isApplying;
		private bool isSyncingControls;

		/// <summary>Header separator currently being dragged, if any.</summary>
		private Border? activeColumnSplitter;
		private double columnDragStartX;
		private double columnDragStartOriginal;
		private double columnDragStartNew;
		private double columnDragStartPosition;

		/// <summary>Exposed for x:Bind paths rooted at the active view model.</summary>
		public BatchRenameViewModel? Vm => vm;

		/// <summary>Column widths shared by the column header and every preview row.</summary>
		public BatchRenameColumnLayout ColumnLayout { get; } = new();

		public BatchRenameOverlayPresenter()
		{
			InitializeComponent();

			Loaded += BatchRenameOverlayPresenter_Loaded;
			Unloaded += BatchRenameOverlayPresenter_Unloaded;
			ActualThemeChanged += BatchRenameOverlayPresenter_ActualThemeChanged;
			RootGrid.SizeChanged += RootGrid_SizeChanged;
		}

		private void BatchRenameOverlayPresenter_Loaded(object sender, RoutedEventArgs e)
		{
			Instance = this;
			RefreshStyleCache();
		}

		private void BatchRenameOverlayPresenter_Unloaded(object sender, RoutedEventArgs e)
		{
			if (Instance == this)
				Instance = null;
		}

		private void BatchRenameOverlayPresenter_ActualThemeChanged(FrameworkElement sender, object args)
		{
			RefreshStyleCache();
			if (vm is not null)
				RebuildRows();
		}

		// Open / close

		public void Open(IShellPage shellPage, IReadOnlyList<ListedItem> selectedItems)
		{
			ArgumentNullException.ThrowIfNull(shellPage);
			ArgumentNullException.ThrowIfNull(selectedItems);

			RefreshStyleCache();
			ResetSession();

			this.shellPage = shellPage;
			rootPath = shellPage.ShellViewModel?.CurrentFolder?.ItemPath ?? string.Empty;
			presetStore = new RenamePresetStore(Path.Combine(AppRuntime.Current.SettingsDirectory, Constants.LocalSettings.RenamePresetsFileName));

			var renameExecutor = new UiRenameExecutor(new RenameExecutor(), () => applyProgress);
			executor = renameExecutor;
			vm = new BatchRenameViewModel(new RenameScopeResolver(), renameExecutor)
			{
				Filesystem = shellPage.FilesystemHelpers,
			};
			vm.SetSelection(selectedItems, shellPage.ShellViewModel?.CurrentFolder);
			vm.PropertyChanged += Vm_PropertyChanged;
			vm.ApplyCommand.CanExecuteChanged += ApplyCommand_CanExecuteChanged;
			applyProgress = new Progress<string>(ReportApplyProgress);

			// The ruling pins the default scope: the selection when there is one, otherwise the current folder.
			var initialScope = selectedItems.Count > 0 ? RenameScopeOption.SelectedItems : RenameScopeOption.CurrentFolder;
			if (vm.Scope == initialScope)
			{
				// No scope change event will fire, so resolve explicitly.
				_ = vm.ResolveScopeAsync();
			}
			else
			{
				vm.Scope = initialScope;
			}

			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Vm)));
			SyncControlsFromVm();
			ResetSessionUi();
			RebuildRows();

			var settings = Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService;
			ColumnLayout.Apply(settings.PositionColumnWidth, settings.PreviewOriginalColumnRatio);
			ApplyDockState(settings.RulePanelDockedLeft);
			VisualStateManager.GoToState(this, "NormalSizeState", true);
			_ = LoadPresetsAsync();

			IsOpen = true;
			Visibility = Visibility.Visible;
			UpdateDialogSize();

			DispatcherQueue.TryEnqueue(() =>
			{
				if (IsOpen)
					SearchBox.Focus(FocusState.Programmatic);
			});
		}

		public void Close()
		{
			// Same semantics as the disabled Cancel button: an apply in flight cannot be dismissed.
			if (isApplying)
				return;

			if (!IsOpen && vm is null)
				return;

			IsOpen = false;
			Visibility = Visibility.Collapsed;
			ResetSession();
		}

		private void ResetSession()
		{
			if (vm is not null)
			{
				vm.CancelResolveCommand.Execute(null);
				vm.PropertyChanged -= Vm_PropertyChanged;
				vm.ApplyCommand.CanExecuteChanged -= ApplyCommand_CanExecuteChanged;
			}

			vm = null;
			shellPage = null;
			editingRow = null;
			wrappers = [];
			wrapperByRow = new();
			lastRebuiltRows = [];
			presets = [];
			PreviewList.ItemsSource = null;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Vm)));
		}

		private void ResetSessionUi()
		{
			NoticeText.Text = string.Empty;
			ProgressText.Text = string.Empty;
			ResolveErrorText.Text = string.Empty;
			ResolveErrorText.Visibility = Visibility.Collapsed;
			StatusPanel.Visibility = Visibility.Collapsed;
			ApplyRing.IsActive = false;
			isApplying = false;
		}

		// View model change handling

		private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (vm is null)
				return;

			switch (e.PropertyName)
			{
				case nameof(BatchRenameViewModel.Rows):
					RebuildRows();
					break;
				case nameof(BatchRenameViewModel.VisibleRows):
					if (!ReferenceEquals(lastRebuiltRows, vm.Rows))
						RebuildRows();
					else
						UpdateList();
					break;
				case nameof(BatchRenameViewModel.Counts):
					UpdateStatusUi();
					break;
				case nameof(BatchRenameViewModel.IsResolving):
					UpdateStatusUi();
					break;
				case nameof(BatchRenameViewModel.ResolveError):
					ResolveErrorText.Text = vm.ResolveError is null
						? string.Empty
						: string.Format(Strings.BatchRenameResolveFailed.GetLocalizedResource(), vm.ResolveError);
					ResolveErrorText.Visibility = vm.ResolveError is null ? Visibility.Collapsed : Visibility.Visible;
					break;
				case nameof(BatchRenameViewModel.PasteTruncated):
					SetNotice(vm.PasteTruncated
						? Strings.BatchRenamePasteTruncated.GetLocalizedResource()
						: string.Empty);
					break;
				case nameof(BatchRenameViewModel.Rule):
				case nameof(BatchRenameViewModel.Scope):
				case nameof(BatchRenameViewModel.Depth):
				case nameof(BatchRenameViewModel.IncludeFiles):
				case nameof(BatchRenameViewModel.IncludeFolders):
				case nameof(BatchRenameViewModel.ConflictStrategy):
				case nameof(BatchRenameViewModel.PreviewFilter):
					SyncControlsFromVm();
					UpdateStatusUi();
					break;
			}
		}

		private void ApplyCommand_CanExecuteChanged(object? sender, EventArgs e)
		{
			UpdateApplyUi();
		}

		/// <summary>Recreates every row wrapper from the view model's current rows, then regroups the list.</summary>
		private void RebuildRows()
		{
			if (vm is null)
				return;

			RefreshStyleCache();
			bool withSubfolders = vm.Scope == RenameScopeOption.CurrentFolderWithSubfolders;

			wrappers = new List<BatchRenameRowViewModel>(vm.Rows.Count);
			wrapperByRow = new Dictionary<RenamePreviewRow, BatchRenameRowViewModel>(vm.Rows.Count);
			foreach (RenamePreviewRow row in vm.Rows)
			{
				(string group, string position) = ComputeGroupAndPosition(row, rootPath, withSubfolders);
				BatchRenameRowViewModel wrapper = new(row, group, position, withSubfolders, ColumnLayout, OnRowStateChanged);
				wrappers.Add(wrapper);
				wrapperByRow[row] = wrapper;
			}

			lastRebuiltRows = vm.Rows;
			UpdateList();
		}

		/// <summary>Flattens the visible rows into the list and refreshes every derived status area.
		/// The rows render flat on purpose: a grouped CollectionViewSource over List-based groups
		/// failed to materialize items under WinUI 3, and the position column already conveys the folder.</summary>
		private void UpdateList()
		{
			if (vm is null)
				return;

			List<BatchRenameRowViewModel> flat = [];
			foreach (RenamePreviewRow row in vm.VisibleRows)
			{
				if (wrapperByRow.TryGetValue(row, out BatchRenameRowViewModel? wrapper))
					flat.Add(wrapper);
			}

			PreviewList.ItemsSource = flat;
			UpdateStatusUi();
		}

		private static (string Group, string Position) ComputeGroupAndPosition(RenamePreviewRow row, string rootPath, bool withSubfolders)
		{
			string dir = Path.GetDirectoryName(row.Target.FullPath) ?? string.Empty;
			if (!withSubfolders)
				return (Strings.BatchRenameGroupCurrentFolder.GetLocalizedResource(), string.Empty);

			// Paths are relative to the current folder itself: a "D:\photos\京都" under the root
			// "D:\photos" shows group "京都 · Level 1" and position "京都\", matching the depth
			// stepper's "levels 1–N". A drive root keeps its label as the group.
			string root = rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			if (root.Length == 0)
				return (dir, dir);

			if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase) || string.Equals(dir, rootPath, StringComparison.OrdinalIgnoreCase))
				return (Strings.BatchRenameGroupCurrentFolder.GetLocalizedResource(), ".");

			if (
				dir.Length > root.Length + 1 &&
				(dir[root.Length] == Path.DirectorySeparatorChar || dir[root.Length] == Path.AltDirectorySeparatorChar) &&
				dir.StartsWith(root, StringComparison.OrdinalIgnoreCase))
			{
				string relative = dir[(root.Length + 1)..];
				int level = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
				return (
					string.Format(Strings.BatchRenameGroupLevelFormat.GetLocalizedResource(), relative, level),
					relative + Path.DirectorySeparatorChar);
			}

			return (dir, dir);
		}

		private void UpdateStatusUi()
		{
			if (vm is null)
				return;

			RenamePreviewCounts counts = vm.Counts;
			int toChange = counts.Changed + counts.Manual + counts.Sequenced + counts.Overwrite;
			int conflicts = counts.Sequenced + counts.Skipped + counts.Overwrite;
			int excluded = wrappers.Count(wrapper => !wrapper.Source.IsIncluded);

			FilterAllItem.Content = $"{Strings.BatchRenameFilterAll.GetLocalizedResource()} ({counts.Total})";
			FilterChangedItem.Content = $"{Strings.BatchRenameFilterChanged.GetLocalizedResource()} ({toChange})";
			FilterSequencedItem.Content = $"{Strings.BatchRenameFilterSequenced.GetLocalizedResource()} ({counts.Sequenced + counts.Skipped})";

			StatsText.Text = string.Format(
				Strings.BatchRenameStatsFormat.GetLocalizedResource(),
				toChange,
				counts.Sequenced,
				counts.Unchanged,
				excluded);

			ConflictPanel.Visibility = conflicts > 0 || counts.Error > 0 ? Visibility.Visible : Visibility.Collapsed;
			ConflictText.Text = string.Format(
				Strings.BatchRenameConflictSummaryFormat.GetLocalizedResource(),
				conflicts,
				counts.Error);

			string scopeSummary = vm.Scope switch
			{
				RenameScopeOption.SelectedItems => Strings.BatchRenameScopeSelectedItems.GetLocalizedResource(),
				RenameScopeOption.CurrentFolder => Strings.BatchRenameScopeCurrentFolder.GetLocalizedResource(),
				_ => string.Format(Strings.BatchRenameScopeWithSubfoldersFormat.GetLocalizedResource(), vm.Depth),
			};
			SubtitleText.Text = string.Format(
				Strings.BatchRenameSubtitleFormat.GetLocalizedResource(),
				rootPath,
				scopeSummary,
				counts.Total);

			ScopeSelectedCountText.Text = vm.Scope == RenameScopeOption.SelectedItems ? counts.Total.ToString() : string.Empty;
			ScopeFolderCountText.Text = vm.Scope == RenameScopeOption.CurrentFolder ? counts.Total.ToString() : string.Empty;
			ScopeSubfoldersCountText.Text = vm.Scope == RenameScopeOption.CurrentFolderWithSubfolders ? counts.Total.ToString() : string.Empty;

			bool withSubfolders = vm.Scope == RenameScopeOption.CurrentFolderWithSubfolders;
			HeaderPositionCell.Visibility = withSubfolders ? Visibility.Visible : Visibility.Collapsed;
			HeaderPositionSplitter.Visibility = withSubfolders ? Visibility.Visible : Visibility.Collapsed;
			DepthPanel.Visibility = withSubfolders ? Visibility.Visible : Visibility.Collapsed;

			ResolvingRing.IsActive = vm.IsResolving;
			EmptyStatePanel.Visibility = vm.IsResolving || vm.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

			UpdateApplyUi();
		}

		private void UpdateApplyUi()
		{
			if (vm is null)
				return;

			ApplyButton.IsEnabled = !isApplying && vm.ApplyCommand.CanExecute(null);
			CancelButton.IsEnabled = !isApplying;
			ApplyRing.IsActive = isApplying;
			StatusPanel.Visibility = isApplying || NoticeText.Text.Length > 0 || vm.IsResolving
				? Visibility.Visible
				: Visibility.Collapsed;
		}

		private void OnRowStateChanged()
		{
			vm?.ApplyCommand.NotifyCanExecuteChanged();
			UpdateStatusUi();
		}

		private void SetNotice(string text)
		{
			NoticeText.Text = text;
			UpdateApplyUi();
		}

		private void RefreshStyleCache()
		{
			string key = ActualTheme switch
			{
				ElementTheme.Dark => "Dark",
				ElementTheme.Light => "Light",
				_ => "Default",
			};

			if (Resources.ThemeDictionaries.TryGetValue(key, out object? dictionary) || Resources.ThemeDictionaries.TryGetValue("Default", out dictionary))
				BatchRenameRowStyle.Refresh((ResourceDictionary)dictionary!);
		}

		private void SyncControlsFromVm()
		{
			if (vm is null)
				return;

			isSyncingControls = true;

			RenameRule rule = vm.Rule;
			FindBox.Text = rule.Find;
			ReplaceBox.Text = rule.ReplaceWith;
			PrefixBox.Text = rule.Prefix;
			SuffixBox.Text = rule.Suffix;
			MatchAllCheck.IsChecked = rule.MatchAllOccurrences;
			CaseSensitiveCheck.IsChecked = rule.CaseSensitive;
			SkipPrefixCheck.IsChecked = rule.SkipItemsWithPrefix;
			InsertBeforeExtensionCheck.IsChecked = rule.InsertBeforeExtension;
			TemplateSegmented.SelectedIndex = (int)rule.Template;
			ModeSegmented.SelectedIndex = (int)rule.Mode;
			ApplyToSegmented.SelectedIndex = (int)rule.ApplyTo;
			CaseCombo.SelectedIndex = (int)rule.CaseConversion;
			FindReplacePanel.Visibility = rule.Template == RenameTemplate.FindReplace ? Visibility.Visible : Visibility.Collapsed;
			PrependPanel.Visibility = rule.Template == RenameTemplate.Prepend ? Visibility.Visible : Visibility.Collapsed;
			AppendPanel.Visibility = rule.Template == RenameTemplate.Append ? Visibility.Visible : Visibility.Collapsed;

			ScopeSelectedRadio.IsChecked = vm.Scope == RenameScopeOption.SelectedItems;
			ScopeFolderRadio.IsChecked = vm.Scope == RenameScopeOption.CurrentFolder;
			ScopeSubfoldersRadio.IsChecked = vm.Scope == RenameScopeOption.CurrentFolderWithSubfolders;
			DepthValueText.Text = vm.Depth.ToString();
			DepthRangeText.Text = string.Format(Strings.BatchRenameDepthRangeFormat.GetLocalizedResource(), vm.Depth);
			IncludeFilesCheck.IsChecked = vm.IncludeFiles;
			IncludeFoldersCheck.IsChecked = vm.IncludeFolders;
			StrategyCombo.SelectedIndex = (int)vm.ConflictStrategy;
			FilterSegmented.SelectedIndex = (int)vm.PreviewFilter;

			isSyncingControls = false;
		}

		// Keyboard

		private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			bool ctrl = HotKeyHelpers.GetCurrentKeyModifiers().HasFlag(KeyModifiers.Ctrl);

			if (ctrl && e.Key is VirtualKey.H)
			{
				// Ctrl+H focuses the rule's find box while the overlay is open; the global accelerator is suppressed.
				e.Handled = true;
				FindBox.Focus(FocusState.Programmatic);
				FindBox.SelectAll();
			}
			else if (e.Key is VirtualKey.Escape)
			{
				e.Handled = true;
				if (editingRow is not null)
					CancelEdit(editingRow);
				else
					Close();
			}
			else if (e.Key is VirtualKey.F2)
			{
				e.Handled = true;
				MoveToNextEditableRow();
			}
			else if (e.Key is VirtualKey.Enter && !ctrl)
			{
				e.Handled = true;
				if (editingRow is not null)
					CommitEdit(editingRow);
				else
					_ = ApplyAsync();
			}
		}

		// Inline row editing

		private void NewNameCell_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is BatchRenameRowViewModel wrapper)
			{
				e.Handled = true;
				BeginEdit(wrapper);
			}
		}

		private void EditBox_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key is VirtualKey.Enter)
			{
				e.Handled = true;
				if (editingRow is not null)
					CommitEdit(editingRow);
			}
			else if (e.Key is VirtualKey.Escape)
			{
				e.Handled = true;
				if (editingRow is not null)
					CancelEdit(editingRow);
			}
		}

		private void CommitEditButton_Click(object sender, RoutedEventArgs e)
		{
			if (editingRow is not null)
				CommitEdit(editingRow);
		}

		private void CancelEditButton_Click(object sender, RoutedEventArgs e)
		{
			if (editingRow is not null)
				CancelEdit(editingRow);
		}

		private void ResetRowButton_Click(object sender, RoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is not BatchRenameRowViewModel wrapper || vm is null)
				return;

			if (editingRow == wrapper)
			{
				wrapper.IsEditing = false;
				editingRow = null;
			}

			if (wrapperByRow.ContainsKey(wrapper.Source))
				vm.ResetManualName(wrapper.Source);
		}

		private void MoveToNextEditableRow()
		{
			if (wrappers.Count == 0)
				return;

			int start = editingRow is null ? wrappers.Count - 1 : wrappers.IndexOf(editingRow);
			if (editingRow is not null)
			{
				if (start >= 0)
					CommitEdit(editingRow);
				else
					CancelEdit(editingRow);
			}

			for (int offset = 1; offset <= wrappers.Count; offset++)
			{
				BatchRenameRowViewModel candidate = wrappers[(start + offset + wrappers.Count) % wrappers.Count];
				if (!candidate.Source.IsIncluded)
					continue;

				BeginEdit(candidate);
				return;
			}
		}

		private void BeginEdit(BatchRenameRowViewModel wrapper)
		{
			if (editingRow == wrapper)
				return;

			if (editingRow is not null)
			{
				if (wrappers.Contains(editingRow))
					CommitEdit(editingRow);
				else
					CancelEdit(editingRow);
			}

			editingRow = wrapper;
			wrapper.EditText = wrapper.Source.FinalName;
			wrapper.IsEditing = true;
			PreviewList.ScrollIntoView(wrapper);
			FocusEditBox(wrapper);
		}

		/// <summary>
		/// Focuses the row's edit box once its container is realized. Scrolling to a virtualized row
		/// realizes it asynchronously, so the lookup runs one dispatcher pass later; if the container
		/// still is not realized by then, the focus is dropped and the user reopens the editor.
		/// </summary>
		private void FocusEditBox(BatchRenameRowViewModel wrapper)
		{
			DispatcherQueue.TryEnqueue(() =>
			{
				if (editingRow != wrapper || PreviewList.ContainerFromItem(wrapper) is not ListViewItem container)
					return;

				if (container.FindDescendant<TextBox>() is { } box)
				{
					box.Focus(FocusState.Programmatic);
					box.SelectAll();
				}
			});
		}

		/// <summary>Commits the edit through the view model so counts and the apply gate refresh.</summary>
		private void CommitEdit(BatchRenameRowViewModel wrapper)
		{
			wrapper.IsEditing = false;
			if (editingRow == wrapper)
				editingRow = null;

			// A rebuild may have replaced the rows; only rows still present can be committed.
			if (vm is not null && wrapperByRow.ContainsKey(wrapper.Source))
				vm.SetManualName(wrapper.Source, wrapper.EditText);
		}

		private void CancelEdit(BatchRenameRowViewModel wrapper)
		{
			wrapper.IsEditing = false;
			if (editingRow == wrapper)
				editingRow = null;
		}

		// Rule inputs. RenameRule is an immutable record, so every control writes a new instance.

		private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { Find = FindBox.Text };
		}

		private void ReplaceBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { ReplaceWith = ReplaceBox.Text };
		}

		private void PrefixBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { Prefix = PrefixBox.Text };
		}

		private void SuffixBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { Suffix = SuffixBox.Text };
		}

		private void RuleFlag_CheckChanged(object sender, RoutedEventArgs e)
		{
			if (isSyncingControls || vm is null)
				return;

			vm.Rule = vm.Rule with
			{
				MatchAllOccurrences = MatchAllCheck.IsChecked == true,
				CaseSensitive = CaseSensitiveCheck.IsChecked == true,
				SkipItemsWithPrefix = SkipPrefixCheck.IsChecked == true,
				InsertBeforeExtension = InsertBeforeExtensionCheck.IsChecked == true,
			};
		}

		private void TemplateSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && TemplateSegmented.SelectedIndex >= 0)
				vm.ApplyTemplate((RenameTemplate)TemplateSegmented.SelectedIndex);
		}

		private void ModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && ModeSegmented.SelectedIndex >= 0)
				vm.Rule = vm.Rule with { Mode = (RenameMode)ModeSegmented.SelectedIndex };
		}

		private void ApplyToSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && ApplyToSegmented.SelectedIndex >= 0)
				vm.Rule = vm.Rule with { ApplyTo = (RenameApplyTo)ApplyToSegmented.SelectedIndex };
		}

		private void CaseCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && CaseCombo.SelectedIndex >= 0)
				vm.Rule = vm.Rule with { CaseConversion = (RenameCaseConversion)CaseCombo.SelectedIndex };
		}

		// Scope

		private void ScopeRadio_Checked(object sender, RoutedEventArgs e)
		{
			if (isSyncingControls || vm is null)
				return;

			vm.Scope = sender == ScopeSelectedRadio
				? RenameScopeOption.SelectedItems
				: sender == ScopeFolderRadio
					? RenameScopeOption.CurrentFolder
					: RenameScopeOption.CurrentFolderWithSubfolders;
		}

		private void DepthMinusButton_Click(object sender, RoutedEventArgs e)
		{
			if (vm is not null)
				vm.Depth--;
		}

		private void DepthPlusButton_Click(object sender, RoutedEventArgs e)
		{
			if (vm is not null)
				vm.Depth++;
		}

		private void IncludeFlag_CheckChanged(object sender, RoutedEventArgs e)
		{
			if (isSyncingControls || vm is null)
				return;

			vm.IncludeFiles = IncludeFilesCheck.IsChecked == true;
			vm.IncludeFolders = IncludeFoldersCheck.IsChecked == true;
		}

		// Variables

		private void AddCounterChip_Click(object sender, RoutedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { ReplaceWith = vm.Rule.ReplaceWith + CounterVariable };
		}

		private void AddDateChip_Click(object sender, RoutedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { ReplaceWith = vm.Rule.ReplaceWith + DateVariable };
		}

		private void AddFolderChip_Click(object sender, RoutedEventArgs e)
		{
			if (!isSyncingControls && vm is not null)
				vm.Rule = vm.Rule with { ReplaceWith = vm.Rule.ReplaceWith + FolderVariable };
		}

		private void NumberingPatternChip_Click(object sender, RoutedEventArgs e)
		{
			if (vm is null)
				return;

			vm.ApplyTemplate(RenameTemplate.FindReplace);
			vm.ApplyPatternPreset(NumberingPattern);
		}

		private void DatePatternChip_Click(object sender, RoutedEventArgs e)
		{
			if (vm is null)
				return;

			vm.ApplyTemplate(RenameTemplate.FindReplace);
			vm.ApplyPatternPreset(DatePattern);
		}

		// Clipboard

		private void CopyOriginalButton_Click(object sender, RoutedEventArgs e)
		{
			if (vm is null || vm.Rows.Count == 0)
				return;

			try
			{
				DataPackage package = new();
				package.SetText(vm.CopyOriginalNames());
				Clipboard.SetContent(package);
			}
			catch (Exception ex)
			{
				// Clipboard access is a COM call and can fail while another process holds it.
				App.Logger.LogWarning(ex, "The original names could not be copied.");
				SetNotice(Strings.BatchRenameClipboardFailed.GetLocalizedResource());
			}
		}

		private async void PasteNewButton_Click(object sender, RoutedEventArgs e)
		{
			if (vm is null)
				return;

			try
			{
				DataPackageView content = Clipboard.GetContent();
				if (!content.Contains(StandardDataFormats.Text))
					return;

				string text = await content.GetTextAsync();
				vm.PasteNewNames(text);

				// A paste without truncation clears the previous paste's notice itself: the flag
				// only raises a change when it flips to true.
				if (!vm.PasteTruncated)
					SetNotice(string.Empty);
			}
			catch (Exception ex)
			{
				// Clipboard access is a COM call and can fail while another process holds it.
				App.Logger.LogWarning(ex, "The new names could not be pasted.");
				SetNotice(Strings.BatchRenameClipboardFailed.GetLocalizedResource());
			}
		}

		// Presets

		private async Task LoadPresetsAsync()
		{
			try
			{
				presets = [.. await presetStore.LoadAsync()];
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "The rename presets could not be loaded.");
				presets = [];
			}

			isSyncingControls = true;
			PresetCombo.Items.Clear();
			foreach (RenamePreset preset in presets)
				PresetCombo.Items.Add(preset.Name);
			isSyncingControls = false;

			string last = Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.LastPresetName;
			int index = presets.FindIndex(preset => string.Equals(preset.Name, last, StringComparison.OrdinalIgnoreCase));
			if (index >= 0)
			{
				isSyncingControls = true;
				PresetCombo.SelectedIndex = index;
				isSyncingControls = false;
			}
		}

		private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			DeletePresetButton.IsEnabled = PresetCombo.SelectedIndex >= 0;
			if (isSyncingControls || vm is null || PresetCombo.SelectedIndex < 0 || PresetCombo.SelectedIndex >= presets.Count)
				return;

			ApplyPreset(presets[PresetCombo.SelectedIndex]);
		}

		private void ApplyPreset(RenamePreset preset)
		{
			if (vm is null)
				return;

			isSyncingControls = true;
			vm.Rule = preset.Rule;
			vm.Scope = preset.Scope;
			vm.Depth = preset.Depth;
			vm.IncludeFiles = preset.IncludeFiles;
			vm.IncludeFolders = preset.IncludeFolders;
			isSyncingControls = false;

			SyncControlsFromVm();
			Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.LastPresetName = preset.Name;
		}

		private async void SavePresetButton_Click(object sender, RoutedEventArgs e)
		{
			if (vm is null)
				return;

			TextBox input = new()
			{
				Header = Strings.BatchRenameSavePresetPrompt.GetLocalizedResource(),
			};

			ContentDialog dialog = new()
			{
				Title = Strings.BatchRenameSavePresetTitle.GetLocalizedResource(),
				Content = input,
				PrimaryButtonText = Strings.Save.GetLocalizedResource(),
				CloseButtonText = Strings.Cancel.GetLocalizedResource(),
				XamlRoot = XamlRoot,
			};

			if (await dialog.ShowAsync() != ContentDialogResult.Primary || input.Text.Trim().Length == 0)
				return;

			string name = input.Text.Trim();
			RenamePreset preset = new(name, vm.Rule, vm.Scope, vm.Depth, vm.IncludeFiles, vm.IncludeFolders);
			int existing = presets.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
			if (existing >= 0)
				presets[existing] = preset;
			else
				presets.Add(preset);

			await SavePresetsAsync();
			RefreshPresetCombo(name);
			Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.LastPresetName = name;
		}

		private async void DeletePresetButton_Click(object sender, RoutedEventArgs e)
		{
			if (PresetCombo.SelectedIndex < 0 || PresetCombo.SelectedIndex >= presets.Count)
				return;

			string name = presets[PresetCombo.SelectedIndex].Name;
			presets.RemoveAt(PresetCombo.SelectedIndex);
			await SavePresetsAsync();
			RefreshPresetCombo(null);

			var settings = Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService;
			if (string.Equals(settings.LastPresetName, name, StringComparison.OrdinalIgnoreCase))
				settings.LastPresetName = string.Empty;
		}

		private async Task SavePresetsAsync()
		{
			try
			{
				await presetStore.SaveAsync(presets);
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "The rename presets could not be saved.");
			}
		}

		private void RefreshPresetCombo(string? selectName)
		{
			isSyncingControls = true;
			PresetCombo.Items.Clear();
			foreach (RenamePreset preset in presets)
				PresetCombo.Items.Add(preset.Name);

			int index = selectName is null ? -1 : presets.FindIndex(p => string.Equals(p.Name, selectName, StringComparison.OrdinalIgnoreCase));
			PresetCombo.SelectedIndex = index;
			DeletePresetButton.IsEnabled = index >= 0;
			isSyncingControls = false;
		}

		// Strategy / filter / window chrome

		private void StrategyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && StrategyCombo.SelectedIndex >= 0)
				vm.ConflictStrategy = (ConflictStrategy)StrategyCombo.SelectedIndex;
		}

		private void FilterSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (!isSyncingControls && vm is not null && FilterSegmented.SelectedIndex >= 0)
				vm.PreviewFilter = (PreviewFilter)FilterSegmented.SelectedIndex;
		}

		private void DockButton_Click(object sender, RoutedEventArgs e)
		{
			bool dockedLeft = !ApplyDockState(null);
			ApplyDockState(dockedLeft);
			Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.RulePanelDockedLeft = dockedLeft;
		}

		/// <summary>Applies a dock state; passing null keeps the current one. Returns the applied state.</summary>
		private bool ApplyDockState(bool? dockedLeft)
		{
			bool effective = dockedLeft ?? VisualStateManager.GetVisualStateGroups(RootGrid)
				.First(group => group.Name == "DockStates").CurrentState?.Name == "DockLeftState";
			VisualStateManager.GoToState(this, effective ? "DockLeftState" : "DockRightState", true);
			DockIcon.Glyph = effective ? "\uE90C" : "\uE90D";
			DockLabel.Text = (effective ? Strings.BatchRenameDockLeftLabel : Strings.BatchRenameDockRightLabel).GetLocalizedResource();
			ApplyRulePanelWidth(effective);
			UpdateDialogSize();
			return effective;
		}

		/// <summary>
		/// Keeps the rules panel at its persisted width and lets the preview take the rest,
		/// independent of which side the panel is docked to.
		/// </summary>
		private void ApplyRulePanelWidth(bool dockedLeft)
		{
			double width = Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.RulePanelWidth;
			GridLength panelWidth = new(Math.Clamp(width, RulePanelMinWidth, 640), GridUnitType.Pixel);
			GridLength remainingWidth = new(1, GridUnitType.Star);

			// The panels swap grid cells when docked left, so the fixed width must follow the cell
			// that currently holds the rules panel.
			PreviewColumn.Width = dockedLeft ? panelWidth : remainingWidth;
			RulesColumn.Width = dockedLeft ? remainingWidth : panelWidth;
			PreviewColumn.MinWidth = dockedLeft ? RulePanelMinWidth : PreviewMinWidth;
			RulesColumn.MinWidth = dockedLeft ? PreviewMinWidth : RulePanelMinWidth;
		}

		private void RulesPanelSplitter_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
		{
			if (RulesPanel.ActualWidth > 0)
				Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService.RulePanelWidth = RulesPanel.ActualWidth;
		}

		// Preview column resizing

		private void ColumnSplitter_PointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is not Border splitter)
				return;

			activeColumnSplitter = splitter;
			columnDragStartX = e.GetCurrentPoint(RootGrid).Position.X;
			columnDragStartOriginal = HeaderOriginalColumn.ActualWidth;
			columnDragStartNew = HeaderNewColumn.ActualWidth;
			columnDragStartPosition = ColumnLayout.PositionWidth;
			splitter.CapturePointer(e.Pointer);
			e.Handled = true;
		}

		private void ColumnSplitter_PointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (activeColumnSplitter is null || !ReferenceEquals(sender, activeColumnSplitter))
				return;

			double delta = e.GetCurrentPoint(RootGrid).Position.X - columnDragStartX;

			if (string.Equals(activeColumnSplitter.Tag as string, "Position", StringComparison.Ordinal))
			{
				double maxWidth = ColumnHeaderGrid.ActualWidth - 28 - 2 - 40 - (2 * BatchRenameColumnLayout.MinNameColumnWidth);
				ColumnLayout.PositionWidth = Math.Clamp(
					columnDragStartPosition + delta,
					BatchRenameColumnLayout.MinPositionColumnWidth,
					Math.Max(BatchRenameColumnLayout.MinPositionColumnWidth, maxWidth));
			}
			else
			{
				double total = columnDragStartOriginal + columnDragStartNew;
				if (total <= 0)
					return;

				double original = Math.Clamp(
					columnDragStartOriginal + delta,
					BatchRenameColumnLayout.MinNameColumnWidth,
					total - BatchRenameColumnLayout.MinNameColumnWidth);
				ColumnLayout.OriginalWidth = new GridLength(original, GridUnitType.Star);
				ColumnLayout.NewWidth = new GridLength(total - original, GridUnitType.Star);
			}

			e.Handled = true;
		}

		private void ColumnSplitter_PointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!ReferenceEquals(sender, activeColumnSplitter))
				return;

			EndColumnDrag();
			e.Handled = true;
		}

		private void ColumnSplitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
		{
			if (ReferenceEquals(sender, activeColumnSplitter))
				EndColumnDrag();
		}

		private void ColumnSplitter_PointerEntered(object sender, PointerRoutedEventArgs e)
		{
			if (sender is UIElement element)
				element.ChangeCursor(InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast));
		}

		private void ColumnSplitter_PointerExited(object sender, PointerRoutedEventArgs e)
		{
			if (activeColumnSplitter is null && sender is UIElement element)
				element.ChangeCursor(InputSystemCursor.Create(InputSystemCursorShape.Arrow));
		}

		private void EndColumnDrag()
		{
			if (activeColumnSplitter is null)
				return;

			Border splitter = activeColumnSplitter;
			activeColumnSplitter = null;
			splitter.ReleasePointerCaptures();
			splitter.ChangeCursor(InputSystemCursor.Create(InputSystemCursorShape.Arrow));

			var settings = Ioc.Default.GetRequiredService<IUserSettingsService>().BatchRenameSettingsService;
			settings.PositionColumnWidth = ColumnLayout.PositionWidth;
			settings.PreviewOriginalColumnRatio = ColumnLayout.OriginalRatio;
		}

		private void MaximizeButton_Click(object sender, RoutedEventArgs e)
		{
			bool maximized = VisualStateManager.GetVisualStateGroups(RootGrid)
				.First(group => group.Name == "SizeStates").CurrentState?.Name == "MaximizedState";

			VisualStateManager.GoToState(this, maximized ? "NormalSizeState" : "MaximizedState", true);
			MaximizeButton.Content = maximized ? "\uE922" : "\uE923";
			UpdateDialogSize();
		}

		private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
		{
			UpdateDialogSize();
		}

		/// <summary>
		/// Sizes the dialog to ~85% of the client area the overlay covers, clamped to a readable
		/// minimum; the maximized visual state fills the whole area. Width/Height are set
		/// explicitly (centered) so every descendant is measured with a finite constraint and the
		/// rules column can never lay out past the dialog bounds.
		/// </summary>
		private void UpdateDialogSize()
		{
			if (RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
				return;

			bool maximized = VisualStateManager.GetVisualStateGroups(RootGrid)
				.First(group => group.Name == "SizeStates").CurrentState?.Name == "MaximizedState";

			double width = Math.Round(RootGrid.ActualWidth * DialogSizeRatio);
			double height = Math.Round(RootGrid.ActualHeight * DialogSizeRatio);
			DialogBorder.Width = maximized
				? RootGrid.ActualWidth
				: Math.Clamp(width, DialogMinWidth, Math.Max(DialogMinWidth, RootGrid.ActualWidth - 32));
			DialogBorder.Height = maximized
				? RootGrid.ActualHeight
				: Math.Clamp(height, DialogMinHeight, Math.Max(DialogMinHeight, RootGrid.ActualHeight - 32));

			// Keep the fixed rules panel from squeezing the preview below its minimum.
			bool dockedLeft = VisualStateManager.GetVisualStateGroups(RootGrid)
				.First(group => group.Name == "DockStates").CurrentState?.Name == "DockLeftState";
			if (dockedLeft)
			{
				RulesColumn.MaxWidth = double.PositiveInfinity;
				PreviewColumn.MaxWidth = Math.Max(
					PreviewColumn.MinWidth,
					DialogBorder.Width - RulesColumn.MinWidth - 16);
			}
			else
			{
				PreviewColumn.MaxWidth = double.PositiveInfinity;
				RulesColumn.MaxWidth = Math.Max(
					RulesColumn.MinWidth,
					DialogBorder.Width - PreviewColumn.MinWidth - 16);
			}
		}

		private void CloseButton_Click(object sender, RoutedEventArgs e)
		{
			Close();
		}

		private void CancelButton_Click(object sender, RoutedEventArgs e)
		{
			Close();
		}

		// Apply

		private async void ApplyButton_Click(object sender, RoutedEventArgs e)
		{
			await ApplyAsync();
		}

		private async Task ApplyAsync()
		{
			if (vm is null || isApplying || !vm.ApplyCommand.CanExecute(null))
				return;

			// Close() nulls the session state, so the refresh below must use the page captured here.
			IShellPage? page = shellPage;

			if (vm.ConflictStrategy == ConflictStrategy.Overwrite && vm.Counts.Overwrite > 0 && !await ConfirmOverwriteAsync())
				return;

			isApplying = true;
			ProgressText.Text = Strings.BatchRenameApplying.GetLocalizedResource();
			UpdateApplyUi();

			List<(string Path, string Error)> failed = [];
			bool canceled = false;
			try
			{
				await vm.ApplyCommand.ExecuteAsync(null);
				if (executor?.LastResult is { } result)
					failed = [.. result.Failed];
			}
			catch (OperationCanceledException)
			{
				canceled = true;
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "The batch rename failed.");
				failed.Add((string.Empty, ex.Message));
			}

			isApplying = false;

			if (IsOpen)
			{
				UpdateApplyUi();
				if (canceled)
					SetNotice(Strings.BatchRenameCanceled.GetLocalizedResource());
			}

			if (!canceled && failed.Count > 0)
				await ShowFailuresAsync(failed);

			if (canceled)
			{
				// Partial renames may have landed; refresh behind the overlay but let the user continue.
				if (page is not null)
					await page.Refresh_Click();
			}
			else
			{
				Close();
				if (page is not null)
					await page.Refresh_Click();
			}
		}

		private void ReportApplyProgress(string message)
		{
			if (isApplying)
				ProgressText.Text = message;
		}

		private async Task<bool> ConfirmOverwriteAsync()
		{
			if (vm is null)
				return false;

			ContentDialog dialog = new()
			{
				Title = Strings.BatchRenameOverwriteConfirmTitle.GetLocalizedResource(),
				Content = string.Format(Strings.BatchRenameOverwriteConfirmMessage.GetLocalizedResource(), vm.Counts.Overwrite),
				PrimaryButtonText = Strings.BatchRenameOverwriteConfirmButton.GetLocalizedResource(),
				CloseButtonText = Strings.Cancel.GetLocalizedResource(),
				XamlRoot = XamlRoot,
			};

			return await dialog.ShowAsync() == ContentDialogResult.Primary;
		}

		private async Task ShowFailuresAsync(IReadOnlyList<(string Path, string Error)> failed)
		{
			ListView list = new()
			{
				MaxHeight = 320,
				SelectionMode = ListViewSelectionMode.None,
				ItemsSource = failed.Select(failure => $"{failure.Path} — {failure.Error}").ToArray(),
			};

			ContentDialog dialog = new()
			{
				Title = Strings.BatchRenameFailuresTitle.GetLocalizedResource(),
				Content = list,
				CloseButtonText = Strings.Close.GetLocalizedResource(),
				XamlRoot = XamlRoot,
			};

			await dialog.ShowAsync();
		}

		/// <summary>
		/// Feeds the executor's per-item progress into the overlay and keeps the last execution result:
		/// the view model forwards a null progress to the executor and drops its return value, while the
		/// overlay is the one that constructs the executor it injects.
		/// </summary>
		private sealed class UiRenameExecutor(RenameExecutor inner, Func<IProgress<string>?> progressSource) : IRenameExecutor
		{
			/// <summary>The result of the last completed execution; null when it never finished.</summary>
			public RenameExecutionResult? LastResult { get; private set; }

			public async Task<RenameExecutionResult> ExecuteAsync(IReadOnlyList<RenameExecutionItem> plan, IFilesystemHelpers fs, IProgress<string>? progress, CancellationToken ct)
			{
				RenameExecutionResult result = await inner.ExecuteAsync(plan, fs, progressSource() ?? progress, ct);
				LastResult = result;
				return result;
			}
		}
	}
}
