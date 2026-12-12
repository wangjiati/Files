// Copyright (c) Files Community
// Licensed under the MIT License.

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
			Unloaded += (_, _) => ViewModel.StopListening();
		}

		private void AiPage_Loaded(object sender, RoutedEventArgs e)
		{
			ViewModel.StartListening();

			// PasswordBox.Password cannot be bound, so the stored key is copied into the control.
			if (ViewModel.GetApiKey() is { Length: > 0 } apiKey)
				ApiKeyPasswordBox.Password = apiKey;
		}

		private void ApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
			=> ViewModel.SetApiKey(ApiKeyPasswordBox.Password);
	}
}
