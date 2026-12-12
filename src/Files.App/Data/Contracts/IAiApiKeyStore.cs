// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAiApiKeyStore
	{
		/// <summary>
		/// Gets a value that indicates whether the API key is stored in the credential vault.
		/// </summary>
		bool IsPersisted { get; }

		/// <summary>
		/// Gets the API key.
		/// </summary>
		string GetApiKey();

		/// <summary>
		/// Sets the API key. An empty value clears the stored key.
		/// </summary>
		void SetApiKey(string key);

		/// <summary>
		/// Clears the API key.
		/// </summary>
		void ClearApiKey();
	}
}
