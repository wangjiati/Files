// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.App.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using WinRT;

namespace Files.App.Views.Settings
{
	internal sealed partial class MindMapPropertiesNavigationArguments(WindowEx window, MindMapPropertiesViewModel viewModel)
	{
		public WindowEx Window { get; } = window;
		public MindMapPropertiesViewModel ViewModel { get; } = viewModel;
	}

	public sealed partial class MindMapPropertiesPage : Page
	{
		private WindowEx? window;
		public MindMapPropertiesViewModel ViewModel { get; private set; } = null!;

		public MindMapPropertiesPage()
		{
			InitializeComponent();
		}

		protected override async void OnNavigatedTo(NavigationEventArgs e)
		{
			base.OnNavigatedTo(e);
			if (e.Parameter is not MindMapPropertiesNavigationArguments args)
				return;

			ViewModel = args.ViewModel;
			window = args.Window;
			window.SetTitleBar(WindowTitleBar);
			ViewModel.Settings.PropertyChanged += Settings_PropertyChanged;
			window.Closed += (_, _) =>
			{
				ViewModel.Settings.PropertyChanged -= Settings_PropertyChanged;
				window = null;
			};

			await ViewModel.LoadAsync();
			if (window is null)
				return;

			Bindings.Update();
			LoadingRing.IsActive = false;
			Picker.Visibility = Visibility.Visible;
			SearchBox.Focus(FocusState.Programmatic);
		}

		private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ILayoutSettingsService.MindMapStructure))
			{
				DispatcherQueue.TryEnqueue(() =>
				{
					if (!MindMapPropertySettings.Supports(ViewModel.Settings.MindMapStructure))
						window?.Close();
				});
			}
		}

		private void AvailableList_ItemClick(object sender, ItemClickEventArgs e)
		{
			if (e.ClickedItem is MindMapPropertyItem item)
				ViewModel.Activate(item);
		}

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(Control))]
		private void AvailableList_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is not MindMapPropertyItem item)
				return;

			switch (e.Key)
			{
				case VirtualKey.Right when item.IsGroup && !item.IsExpanded:
				case VirtualKey.Left when item.IsGroup && item.IsExpanded:
					ViewModel.Activate(item);
					e.Handled = true;
					break;
				case VirtualKey.Left when item.Group is { } group:
					(AvailableList.ContainerFromItem(group) as Control)?.Focus(FocusState.Keyboard);
					e.Handled = true;
					break;
			}
		}

		[DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
		[DynamicWindowsRuntimeCast(typeof(Control))]
		private void SelectedList_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is not MindMapPropertyItem item ||
				!Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
				return;

			var offset = e.Key switch { VirtualKey.Up => -1, VirtualKey.Down => 1, _ => 0 };
			if (offset == 0)
				return;

			ViewModel.Move(item, offset);
			(SelectedList.ContainerFromItem(item) as Control)?.Focus(FocusState.Keyboard);
			e.Handled = true;
		}

		private void SelectedList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
			=> ViewModel.Save();

		private void Close_Click(object sender, RoutedEventArgs e)
			=> window?.Close();
	}
}
