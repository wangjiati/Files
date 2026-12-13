// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Files.App.Views.Settings
{
	public sealed partial class AiPage : Page
	{
		public AiPage()
		{
			InitializeComponent();
			Loaded += AiPage_Loaded;
			Unloaded += AiPage_Unloaded;
		}

		private void AiPage_Loaded(object sender, RoutedEventArgs e)
		{
			ViewModel.StartListening();

			ViewModel.Translation.PropertyChanged += TranslationSlot_PropertyChanged;
			ViewModel.Summary.PropertyChanged += SummarySlot_PropertyChanged;

			// PasswordBox.Password cannot be bound, so the key the view model shows is copied into the control.
			FillApiKey(TranslationApiKeyPasswordBox, ViewModel.Translation.DisplayedApiKey);
			FillApiKey(SummaryApiKeyPasswordBox, ViewModel.Summary.DisplayedApiKey);
		}

		private void AiPage_Unloaded(object sender, RoutedEventArgs e)
		{
			ViewModel.StopListening();

			ViewModel.Translation.PropertyChanged -= TranslationSlot_PropertyChanged;
			ViewModel.Summary.PropertyChanged -= SummarySlot_PropertyChanged;
		}

		private void TranslationSlot_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(AiViewModel.AiServiceSlotViewModel.DisplayedApiKey))
				FillApiKey(TranslationApiKeyPasswordBox, ViewModel.Translation.DisplayedApiKey);
		}

		private void SummarySlot_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(AiViewModel.AiServiceSlotViewModel.DisplayedApiKey))
				FillApiKey(SummaryApiKeyPasswordBox, ViewModel.Summary.DisplayedApiKey);
		}

		private void TranslationApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
			=> ViewModel.Translation.SetApiKey(TranslationApiKeyPasswordBox.Password);

		private void SummaryApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
			=> ViewModel.Summary.SetApiKey(SummaryApiKeyPasswordBox.Password);

		private static void FillApiKey(PasswordBox passwordBox, string apiKey)
		{
			// Writing the same password again would only raise PasswordChanged again.
			if (passwordBox.Password != apiKey)
				passwordBox.Password = apiKey;
		}
	}
}
