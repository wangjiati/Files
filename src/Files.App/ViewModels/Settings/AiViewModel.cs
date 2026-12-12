// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.Extensions.Logging;
using System.Windows.Input;

namespace Files.App.ViewModels.Settings
{
	public sealed partial class AiViewModel : ObservableObject
	{
		private readonly IAiSettingsService AiSettingsService = Ioc.Default.GetRequiredService<IAiSettingsService>();
		private readonly IAiApiKeyStore ApiKeyStore = Ioc.Default.GetRequiredService<IAiApiKeyStore>();
		private readonly IAiClient AiClient = Ioc.Default.GetRequiredService<IAiClient>();
		private readonly IAiTranslationCache TranslationCache = Ioc.Default.GetRequiredService<IAiTranslationCache>();

		public ICommand TestConnectionCommand { get; }
		public ICommand ClearCacheCommand { get; }

		public Dictionary<AiApiType, string> ApiTypes { get; } = new()
		{
			{ AiApiType.OpenAiCompatible, Strings.SettingsAiApiTypeOpenAi.GetLocalizedResource() },
			{ AiApiType.AnthropicMessages, Strings.SettingsAiApiTypeAnthropic.GetLocalizedResource() },
		};

		/// <summary>
		/// Gets the reply languages, starting with the entry that follows the interface language.
		/// </summary>
		public ObservableCollection<AppLanguageItem> Languages { get; }

		private string selectedApiType = null!;
		public string SelectedApiType
		{
			get => selectedApiType;
			set
			{
				if (value is null || !SetProperty(ref selectedApiType, value))
					return;

				AiSettingsService.ApiType = ResolveApiType(value);
			}
		}

		private AppLanguageItem selectedLanguage = null!;
		public AppLanguageItem SelectedLanguage
		{
			get => selectedLanguage;
			set
			{
				if (value is null || !SetProperty(ref selectedLanguage, value))
					return;

				AiSettingsService.TargetLanguage = value.Code;
			}
		}

		private string endpointUrl = null!;
		public string EndpointUrl
		{
			get => endpointUrl;
			set
			{
				if (SetProperty(ref endpointUrl, value))
					AiSettingsService.EndpointUrl = value;
			}
		}

		private string modelName = null!;
		public string ModelName
		{
			get => modelName;
			set
			{
				if (SetProperty(ref modelName, value))
					AiSettingsService.ModelName = value;
			}
		}

		private bool isKeyPersisted;
		public bool IsKeyPersisted
		{
			get => isKeyPersisted;
			private set => SetProperty(ref isKeyPersisted, value);
		}

		private bool showKeyNotPersistedNotice;
		/// <summary>
		/// Gets a value that indicates whether a key is entered but not stored in the credential vault.
		/// </summary>
		public bool ShowKeyNotPersistedNotice
		{
			get => showKeyNotPersistedNotice;
			private set => SetProperty(ref showKeyNotPersistedNotice, value);
		}

		private bool isTesting;
		public bool IsTesting
		{
			get => isTesting;
			private set => SetProperty(ref isTesting, value);
		}

		private string testResult = string.Empty;
		public string TestResult
		{
			get => testResult;
			private set => SetProperty(ref testResult, value);
		}

		public AiViewModel()
		{
			// An empty code makes the AI reply in the interface language.
			AppLanguageItem followAppLanguage = new(string.Empty)
			{
				Name = Strings.SettingsAiTargetLanguageFollow.GetLocalizedResource(),
			};
			Languages = new(AppLanguageHelper.SupportedLanguages.Prepend(followAppLanguage));

			selectedApiType = ResolveApiTypeName(AiSettingsService.ApiType);
			selectedLanguage = ResolveLanguage(AiSettingsService.TargetLanguage);
			endpointUrl = AiSettingsService.EndpointUrl;
			modelName = AiSettingsService.ModelName;
			RefreshKeyState(ApiKeyStore.GetApiKey());

			TestConnectionCommand = new RelayCommand(DoTestConnectionAsync);
			ClearCacheCommand = new RelayCommand(DoClearCache);
		}

		internal void StartListening()
		{
			AiSettingsService.PropertyChanged -= OnSharedSettingChanged;
			AiSettingsService.PropertyChanged += OnSharedSettingChanged;
			RefreshSettings();
		}

		internal void StopListening() => AiSettingsService.PropertyChanged -= OnSharedSettingChanged;

		internal string GetApiKey()
		{
			string key = ApiKeyStore.GetApiKey();
			RefreshKeyState(key);

			return key;
		}

		internal void SetApiKey(string key)
		{
			// Writing the stored key again would remove and re-add its credential.
			if (key == GetApiKey())
				return;

			ApiKeyStore.SetApiKey(key);
			RefreshKeyState(ApiKeyStore.GetApiKey());
		}

		private void OnSharedSettingChanged(object? sender, PropertyChangedEventArgs e) => RefreshSettings(e.PropertyName);

		// Reads the shared settings without writing them back through the property setters.
		private void RefreshSettings(string? name = null)
		{
			if (name is null or nameof(IAiSettingsService.ApiType))
				SetProperty(ref selectedApiType, ResolveApiTypeName(AiSettingsService.ApiType), nameof(SelectedApiType));
			if (name is null or nameof(IAiSettingsService.EndpointUrl))
				SetProperty(ref endpointUrl, AiSettingsService.EndpointUrl, nameof(EndpointUrl));
			if (name is null or nameof(IAiSettingsService.ModelName))
				SetProperty(ref modelName, AiSettingsService.ModelName, nameof(ModelName));
			if (name is null or nameof(IAiSettingsService.TargetLanguage))
				SetProperty(ref selectedLanguage, ResolveLanguage(AiSettingsService.TargetLanguage), nameof(SelectedLanguage));
			if (name is null)
				RefreshKeyState(ApiKeyStore.GetApiKey());
		}

		// The notice only applies to a key that exists and could not be stored.
		private void RefreshKeyState(string key)
		{
			IsKeyPersisted = ApiKeyStore.IsPersisted;
			ShowKeyNotPersistedNotice = !string.IsNullOrEmpty(key) && !ApiKeyStore.IsPersisted;
		}

		// A setting file from a newer version or an edited one can hold an API type this build does not know.
		private string ResolveApiTypeName(AiApiType apiType)
			=> ApiTypes.TryGetValue(apiType, out var name) ? name : ApiTypes[AiApiType.OpenAiCompatible];

		private AiApiType ResolveApiType(string name)
		{
			foreach (var option in ApiTypes)
			{
				if (option.Value == name)
					return option.Key;
			}

			return AiApiType.OpenAiCompatible;
		}

		private AppLanguageItem ResolveLanguage(string code)
			=> string.IsNullOrEmpty(code)
				? Languages[0]
				: Languages.FirstOrDefault(language => language.Code == code) ?? Languages[0];

		private async void DoTestConnectionAsync()
		{
			IsTesting = true;
			TestResult = string.Empty;

			try
			{
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

				await AiClient.CompleteAsync(
					AiPromptKind.TranslateAndSummarizeFolders,
					new AiPromptItem[] { new("test", null, null, null) },
					timeout.Token);

				TestResult = Strings.SettingsAiTestSucceeded.GetLocalizedResource();
			}
			catch (Exception ex)
			{
				App.Logger?.LogWarning(ex, "The AI connection test failed.");
				TestResult = Strings.SettingsAiTestFailed.GetLocalizedResource();
			}
			finally
			{
				IsTesting = false;
			}
		}

		private void DoClearCache() => TranslationCache.Clear();
	}
}
