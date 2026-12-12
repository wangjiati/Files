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
		private const string Resource = "Files:AiApiKey";
		private const string User = "ApiKey";

		private readonly IAiCredentialVault _vault;
		private string _memoryKey = string.Empty;
		private bool _isPersisted;

		public AiApiKeyStore(IAiCredentialVault vault)
		{
			_vault = vault;
		}

		/// <inheritdoc/>
		public bool IsPersisted => _isPersisted;

		/// <inheritdoc/>
		public string GetApiKey()
		{
			string? vaultKey;

			try
			{
				vaultKey = _vault.TryGet(Resource, User);
			}
			catch (Exception)
			{
				vaultKey = null;
			}

			if (!string.IsNullOrEmpty(vaultKey))
			{
				_memoryKey = vaultKey;
				_isPersisted = true;
				return vaultKey;
			}

			return _memoryKey;
		}

		/// <inheritdoc/>
		public void SetApiKey(string key)
		{
			if (string.IsNullOrEmpty(key))
			{
				ClearApiKey();
				return;
			}

			_memoryKey = key;

			try
			{
				_isPersisted = _vault.TrySave(Resource, User, key);
			}
			catch (Exception)
			{
				_isPersisted = false;
			}
		}

		/// <inheritdoc/>
		public void ClearApiKey()
		{
			_memoryKey = string.Empty;
			_isPersisted = false;

			try
			{
				_vault.TryDelete(Resource, User);
			}
			catch (Exception)
			{
				// The key stays in the vault, so a later read reports it as persisted again.
			}
		}
	}
}
