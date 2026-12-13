// Copyright (c) Files Community
// Licensed under the MIT License.

using Windows.Security.Credentials;

namespace Files.App.Utils.AI
{
	internal interface IAiCredentialVault
	{
		bool TrySave(string resource, string user, string secret);

		bool TryDelete(string resource, string user);

		string? TryGet(string resource, string user);
	}

	internal sealed class PasswordVaultCredentialVault : IAiCredentialVault
	{
		public bool TrySave(string resource, string user, string secret)
		{
			try
			{
				var vault = new PasswordVault();

				// Remove an existing credential so that adding the new one cannot fail.
				if (Retrieve(vault, resource, user) is { } existing)
					vault.Remove(existing);

				vault.Add(new PasswordCredential(resource, user, secret));
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		public bool TryDelete(string resource, string user)
		{
			try
			{
				var vault = new PasswordVault();

				if (Retrieve(vault, resource, user) is { } existing)
					vault.Remove(existing);

				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}

		public string? TryGet(string resource, string user)
		{
			try
			{
				var vault = new PasswordVault();

				if (Retrieve(vault, resource, user) is not { } credential)
					return null;

				credential.RetrievePassword();
				return credential.Password;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static PasswordCredential? Retrieve(PasswordVault vault, string resource, string user)
		{
			try
			{
				return vault.Retrieve(resource, user);
			}
			catch (Exception)
			{
				// Thrown when the credential does not exist.
				return null;
			}
		}
	}

	internal sealed class AiApiKeyStore : IAiApiKeyStore
	{
		private const string TranslationResource = "Files:AiApiKey";
		private const string SummaryResource = "Files:AiApiKey:Summary";
		private const string User = "ApiKey";

		private readonly IAiCredentialVault _vault;

		// Each service keeps its own key, so that changing one does not replace the other one.
		private readonly Dictionary<AiServiceSlot, SlotState> _states = new()
		{
			[AiServiceSlot.Translation] = new SlotState(),
			[AiServiceSlot.Summary] = new SlotState(),
		};

		public AiApiKeyStore(IAiCredentialVault vault)
		{
			_vault = vault;
		}

		/// <inheritdoc/>
		public bool IsPersisted(AiServiceSlot slot) => _states[slot].IsPersisted;

		/// <inheritdoc/>
		public string GetApiKey(AiServiceSlot slot)
		{
			var state = _states[slot];
			string? vaultKey;

			try
			{
				vaultKey = _vault.TryGet(GetResource(slot), User);
			}
			catch (Exception)
			{
				vaultKey = null;
			}

			if (!string.IsNullOrEmpty(vaultKey))
			{
				state.MemoryKey = vaultKey;
				state.IsPersisted = true;
				return vaultKey;
			}

			return state.MemoryKey;
		}

		/// <inheritdoc/>
		public void SetApiKey(AiServiceSlot slot, string key)
		{
			var state = _states[slot];

			if (string.IsNullOrEmpty(key))
			{
				state.MemoryKey = string.Empty;
				state.IsPersisted = false;

				try
				{
					_vault.TryDelete(GetResource(slot), User);
				}
				catch (Exception)
				{
					// The key stays in the vault, so a later read reports it as persisted again.
				}

				return;
			}

			state.MemoryKey = key;

			try
			{
				state.IsPersisted = _vault.TrySave(GetResource(slot), User, key);
			}
			catch (Exception)
			{
				state.IsPersisted = false;
			}
		}

		private static string GetResource(AiServiceSlot slot)
			=> slot is AiServiceSlot.Summary ? SummaryResource : TranslationResource;

		private sealed class SlotState
		{
			public string MemoryKey { get; set; } = string.Empty;

			public bool IsPersisted { get; set; }
		}
	}
}
