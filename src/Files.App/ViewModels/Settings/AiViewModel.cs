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
		private readonly IAiTranslationService TranslationService = Ioc.Default.GetRequiredService<IAiTranslationService>();
		private readonly IAiTranslationCache TranslationCache = Ioc.Default.GetRequiredService<IAiTranslationCache>();

		/// <summary>
		/// Gets the settings of the service that translates item names.
		/// </summary>
		public AiServiceSlotViewModel Translation { get; }

		/// <summary>
		/// Gets the settings of the service that summarizes folders and files.
		/// </summary>
		public AiServiceSlotViewModel Summary { get; }

		public ICommand ClearCacheCommand { get; }

		/// <summary>
		/// Gets the reply languages, starting with the entry that follows the interface language.
		/// </summary>
		public ObservableCollection<AppLanguageItem> Languages { get; }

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

		private bool showSummaryUnavailableNotice;
		/// <summary>
		/// Gets a value that indicates whether the summary service cannot summarize folders and files.
		/// </summary>
		public bool ShowSummaryUnavailableNotice
		{
			get => showSummaryUnavailableNotice;
			private set => SetProperty(ref showSummaryUnavailableNotice, value);
		}

		public AiViewModel()
		{
			// An empty code makes the AI reply in the interface language.
			AppLanguageItem followAppLanguage = new(string.Empty)
			{
				Name = Strings.SettingsAiTargetLanguageFollow.GetLocalizedResource(),
			};
			Languages = new(AppLanguageHelper.SupportedLanguages.Prepend(followAppLanguage));

			selectedLanguage = ResolveLanguage(AiSettingsService.TargetLanguage);

			Translation = new(AiServiceSlot.Translation);
			Summary = new(AiServiceSlot.Summary);

			ClearCacheCommand = new RelayCommand(DoClearCache);
		}

		internal void StartListening()
		{
			AiSettingsService.PropertyChanged -= OnSharedSettingChanged;
			AiSettingsService.PropertyChanged += OnSharedSettingChanged;
			RefreshSettings();
		}

		internal void StopListening() => AiSettingsService.PropertyChanged -= OnSharedSettingChanged;

		private void OnSharedSettingChanged(object? sender, PropertyChangedEventArgs e) => RefreshSettings(e.PropertyName);

		// Reads the shared settings without writing them back through the property setters.
		private void RefreshSettings(string? name = null)
		{
			Translation.Refresh(name);
			Summary.Refresh(name);

			if (name is null or nameof(IAiSettingsService.TargetLanguage))
				SetProperty(ref selectedLanguage, ResolveLanguage(AiSettingsService.TargetLanguage), nameof(SelectedLanguage));

			// A slot that shares the other service depends on the settings of both slots.
			ShowSummaryUnavailableNotice = !TranslationService.CanSummarize;
		}

		private AppLanguageItem ResolveLanguage(string code)
			=> string.IsNullOrEmpty(code)
				? Languages[0]
				: Languages.FirstOrDefault(language => language.Code == code) ?? Languages[0];

		private void DoClearCache() => TranslationCache.Clear();

		/// <summary>
		/// Holds the settings of one AI service slot.
		/// </summary>
		public sealed class AiServiceSlotViewModel : ObservableObject
		{
			// The entry that shares the other service names it, so that the slot it belongs to is not left to guess.
			private readonly AiPresetItem otherServiceItem;

			// The items source of the preset list rejects the read-only list a collection expression builds for
			// IReadOnlyList<T> with E_INVALIDARG, so the presets use the collection of the other settings lists.
			private readonly ObservableCollection<AiPresetItem> allPresets;

			private readonly IAiSettingsService AiSettingsService = Ioc.Default.GetRequiredService<IAiSettingsService>();
			private readonly IAiApiKeyStore ApiKeyStore = Ioc.Default.GetRequiredService<IAiApiKeyStore>();
			private readonly Func<AiServiceSlot, IAiClient> AiClientFactory = Ioc.Default.GetRequiredService<Func<AiServiceSlot, IAiClient>>();
			private readonly AiServiceSlot slot;

			// The own values of the slot, which the resolver ignores while the slot is not used on its own.
			private AiServicePreset? preset;
			private bool usesOtherService;

			// The built-in state the key display was last refreshed with, which the toggle setter cannot change ahead of time.
			private bool lastBuiltInMode;

			private AiPresetItem? selectedPreset;
			private bool usesBuiltInService;
			private bool isBuiltInToggleEnabled;
			private bool areValuesEditable;
			private string endpointUrl = string.Empty;
			private string modelName = string.Empty;
			private string displayedApiKey = string.Empty;
			private bool showKeyNotPersistedNotice;
			private bool isTesting;
			private bool hasTestSucceeded;
			private bool hasTestFailed;

			public ICommand TestConnectionCommand { get; }

			/// <summary>
			/// Gets the presets the slot can be set to, ending with the entry that shares the other service.
			/// </summary>
			public ObservableCollection<AiPresetItem> Presets => allPresets;

			/// <summary>
			/// Gets or sets the selected entry of the preset list.
			/// </summary>
			public AiPresetItem? SelectedPreset
			{
				get => selectedPreset;
				set
				{
					if (value is null || !SetProperty(ref selectedPreset, value))
						return;

					if (value.Id is null)
					{
						WriteUsesOtherService(true);
						return;
					}

					WriteUsesOtherService(false);
					WritePresetId(value.Id);
					FillPresetScheme();
				}
			}

			/// <summary>
			/// Gets a value that indicates whether the slot shares the other service.
			/// </summary>
			public bool UsesOtherService
			{
				get => usesOtherService;
				private set => SetProperty(ref usesOtherService, value);
			}

			/// <summary>
			/// Gets or sets a value that indicates whether the built-in key of the preset is used.
			/// </summary>
			public bool UsesBuiltInKey
			{
				get => usesBuiltInService;
				set
				{
					if (!SetProperty(ref usesBuiltInService, value))
						return;

					WriteUsesBuiltInService(value);

					// Turning the built-in key off leaves only the key to enter, so the scheme of the preset is kept.
					if (!value)
						FillPresetScheme();
				}
			}

			/// <summary>
			/// Gets a value that indicates whether the preset has a built-in key that can be turned on.
			/// </summary>
			public bool IsBuiltInToggleEnabled
			{
				get => isBuiltInToggleEnabled;
				private set => SetProperty(ref isBuiltInToggleEnabled, value);
			}

			/// <summary>
			/// Gets a value that indicates whether the endpoint, the model and the key of the slot are used and can be edited.
			/// </summary>
			public bool AreValuesEditable
			{
				get => areValuesEditable;
				private set => SetProperty(ref areValuesEditable, value);
			}

			public string EndpointUrl
			{
				get => endpointUrl;
				set
				{
					if (SetProperty(ref endpointUrl, value) && areValuesEditable)
						WriteEndpointUrl(value);
				}
			}

			public string ModelName
			{
				get => modelName;
				set
				{
					if (SetProperty(ref modelName, value) && areValuesEditable)
						WriteModelName(value);
				}
			}

			/// <summary>
			/// Gets the key the page shows, which is the built-in key while the built-in service is used.
			/// </summary>
			public string DisplayedApiKey
			{
				get => displayedApiKey;
				private set => SetProperty(ref displayedApiKey, value);
			}

			/// <summary>
			/// Gets a value that indicates whether a key is entered but not stored in the credential vault.
			/// </summary>
			public bool ShowKeyNotPersistedNotice
			{
				get => showKeyNotPersistedNotice;
				private set => SetProperty(ref showKeyNotPersistedNotice, value);
			}

			public bool IsTesting
			{
				get => isTesting;
				private set => SetProperty(ref isTesting, value);
			}

			/// <summary>
			/// Gets a value that indicates whether the last connection test succeeded, which the page shows as its result.
			/// </summary>
			public bool HasTestSucceeded
			{
				get => hasTestSucceeded;
				private set => SetProperty(ref hasTestSucceeded, value);
			}

			/// <summary>
			/// Gets a value that indicates whether the last connection test failed, which the page shows as its result.
			/// </summary>
			public bool HasTestFailed
			{
				get => hasTestFailed;
				private set => SetProperty(ref hasTestFailed, value);
			}

			public AiServiceSlotViewModel(AiServiceSlot slot)
			{
				this.slot = slot;

				otherServiceItem = new(null, slot is AiServiceSlot.Translation
					? Strings.SettingsAiUseSummaryServiceOption.GetLocalizedResource()
					: Strings.SettingsAiUseTranslationServiceOption.GetLocalizedResource());

				allPresets =
				[
					.. AiServicePresets.All.Select(preset => new AiPresetItem(preset.Id, GetPresetName(preset.Id))),
					otherServiceItem,
				];

				TestConnectionCommand = new RelayCommand(DoTestConnectionAsync);

				RefreshState(true);
			}

			internal void Refresh(string? name)
			{
				// The settings of the other slot do not change what this one shows.
				if (name is not null && !IsOwnSetting(name))
					return;

				RefreshState(name is null);
			}

			internal void SetApiKey(string key)
			{
				// A slot that is not used on its own keeps the key it has.
				if (!areValuesEditable)
					return;

				// Writing the stored key again would remove and re-add its credential.
				if (key == ApiKeyStore.GetApiKey(slot))
					return;

				ApiKeyStore.SetApiKey(slot, key);
				RefreshKeyState();
			}

			private void RefreshState(bool full)
			{
				AiServicePreset? currentPreset = GetOwnPreset();
				bool usesOther = ReadUsesOtherService();
				bool usesBuiltIn = ReadUsesBuiltInService();
				bool hasBuiltInService = currentPreset is not null && HasBuiltInService(currentPreset);
				// A slot that shares the other service does not use its own values, whatever they say.
				bool builtIn = hasBuiltInService && usesBuiltIn && !usesOther;

				// The key is only read from the credential vault when what is shown can change.
				bool refreshKey = full
					|| !ReferenceEquals(currentPreset, preset)
					|| usesOther != usesOtherService
					|| builtIn != lastBuiltInMode;

				preset = currentPreset;
				lastBuiltInMode = builtIn;
				UsesOtherService = usesOther;

				SetProperty(ref selectedPreset, ResolveSelectedPreset(), nameof(SelectedPreset));
				SetProperty(ref usesBuiltInService, builtIn, nameof(UsesBuiltInKey));
				SetProperty(ref isBuiltInToggleEnabled, hasBuiltInService && !usesOther, nameof(IsBuiltInToggleEnabled));
				SetProperty(ref areValuesEditable, !builtIn && !usesOther, nameof(AreValuesEditable));
				SetProperty(ref endpointUrl, builtIn ? currentPreset?.DefaultEndpointUrl ?? string.Empty : ReadEndpointUrl(), nameof(EndpointUrl));
				SetProperty(ref modelName, builtIn ? currentPreset?.DefaultModel ?? string.Empty : ReadModelName(), nameof(ModelName));

				if (refreshKey)
					RefreshKeyState();
			}

			private void RefreshKeyState()
			{
				// The key of the user is never shown while the built-in service is used.
				string key = lastBuiltInMode ? preset?.BuiltInApiKey ?? string.Empty : ApiKeyStore.GetApiKey(slot);

				DisplayedApiKey = key;
				ShowKeyNotPersistedNotice = areValuesEditable && !string.IsNullOrEmpty(key) && !ApiKeyStore.IsPersisted(slot);
			}

			private AiPresetItem? ResolveSelectedPreset()
				=> usesOtherService
					? otherServiceItem
					: allPresets.FirstOrDefault(item => item.Id == ReadPresetId());

			private AiServicePreset? GetOwnPreset()
				=> AiServicePresets.TryGet(ReadPresetId(), out var found) ? found : null;

			// Mirrors the built-in check of the resolver, which stays the only place that decides what is sent.
			private static bool HasBuiltInService(AiServicePreset servicePreset)
				=> !string.IsNullOrEmpty(servicePreset.DefaultEndpointUrl)
					&& !string.IsNullOrEmpty(servicePreset.DefaultModel)
					&& !string.IsNullOrEmpty(servicePreset.BuiltInApiKey);

			private static string GetPresetName(string id) => id switch
			{
				"tencent-hy-mt" => Strings.SettingsAiPresetTencentHyMt.GetLocalizedResource(),
				"tencent-hy4-flash" => Strings.SettingsAiPresetTencentHy4Flash.GetLocalizedResource(),
				"openai-chat" => Strings.SettingsAiPresetOpenAi.GetLocalizedResource(),
				"anthropic-messages" => Strings.SettingsAiPresetAnthropic.GetLocalizedResource(),
				_ => id,
			};

			private bool IsOwnSetting(string name)
				=> slot is AiServiceSlot.Translation
					? name is nameof(IAiSettingsService.TranslationPresetId)
						or nameof(IAiSettingsService.TranslationUsesBuiltInService)
						or nameof(IAiSettingsService.TranslationUsesSummaryService)
						or nameof(IAiSettingsService.TranslationEndpointUrl)
						or nameof(IAiSettingsService.TranslationModelName)
					: name is nameof(IAiSettingsService.SummaryPresetId)
						or nameof(IAiSettingsService.SummaryUsesBuiltInService)
						or nameof(IAiSettingsService.SummaryUsesTranslationService)
						or nameof(IAiSettingsService.SummaryEndpointUrl)
						or nameof(IAiSettingsService.SummaryModelName);

			private string ReadPresetId()
				=> slot is AiServiceSlot.Translation ? AiSettingsService.TranslationPresetId : AiSettingsService.SummaryPresetId;

			private bool ReadUsesBuiltInService()
				=> slot is AiServiceSlot.Translation ? AiSettingsService.TranslationUsesBuiltInService : AiSettingsService.SummaryUsesBuiltInService;

			private bool ReadUsesOtherService()
				=> slot is AiServiceSlot.Translation ? AiSettingsService.TranslationUsesSummaryService : AiSettingsService.SummaryUsesTranslationService;

			private string ReadEndpointUrl()
				=> slot is AiServiceSlot.Translation ? AiSettingsService.TranslationEndpointUrl : AiSettingsService.SummaryEndpointUrl;

			private string ReadModelName()
				=> slot is AiServiceSlot.Translation ? AiSettingsService.TranslationModelName : AiSettingsService.SummaryModelName;

			private void WritePresetId(string value)
			{
				if (slot is AiServiceSlot.Translation)
					AiSettingsService.TranslationPresetId = value;
				else
					AiSettingsService.SummaryPresetId = value;
			}

			private void WriteUsesBuiltInService(bool value)
			{
				if (slot is AiServiceSlot.Translation)
					AiSettingsService.TranslationUsesBuiltInService = value;
				else
					AiSettingsService.SummaryUsesBuiltInService = value;
			}

			private void WriteUsesOtherService(bool value)
			{
				if (slot is AiServiceSlot.Translation)
					AiSettingsService.TranslationUsesSummaryService = value;
				else
					AiSettingsService.SummaryUsesTranslationService = value;
			}

			private void WriteEndpointUrl(string value)
			{
				if (slot is AiServiceSlot.Translation)
					AiSettingsService.TranslationEndpointUrl = value;
				else
					AiSettingsService.SummaryEndpointUrl = value;
			}

			private void WriteModelName(string value)
			{
				if (slot is AiServiceSlot.Translation)
					AiSettingsService.TranslationModelName = value;
				else
					AiSettingsService.SummaryModelName = value;
			}

			// A preset that ships an endpoint and a model leaves them in the fields of a slot that has none,
			// so that a slot using its own key only needs the key.
			private void FillPresetScheme()
			{
				if (usesOtherService || GetOwnPreset() is not { DefaultEndpointUrl: { Length: > 0 } endpoint, DefaultModel: { Length: > 0 } model })
					return;

				if (string.IsNullOrEmpty(ReadEndpointUrl()))
					WriteEndpointUrl(endpoint);

				if (string.IsNullOrEmpty(ReadModelName()))
					WriteModelName(model);
			}

			private async void DoTestConnectionAsync()
			{
				IsTesting = true;
				HasTestSucceeded = false;
				HasTestFailed = false;

				try
				{
					using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

					await AiClientFactory(slot).TestAsync(AiSettingsService.ResolveTargetLanguage(), timeout.Token);

					HasTestSucceeded = true;
				}
				catch (Exception ex)
				{
					App.Logger?.LogWarning(ex, "The AI connection test failed.");
					HasTestFailed = true;
				}
				finally
				{
					IsTesting = false;
				}
			}
		}

		/// <summary>
		/// Holds one entry of the preset list of a service slot.
		/// </summary>
		public sealed class AiPresetItem
		{
			/// <summary>
			/// Gets the identifier of the preset, or null for the entry that shares the other service.
			/// </summary>
			public string? Id { get; }

			/// <summary>
			/// Gets the name shown in the list.
			/// </summary>
			public string Name { get; }

			public AiPresetItem(string? id, string name)
			{
				Id = id;
				Name = name;
			}

			public override string ToString() => Name;
		}
	}
}
