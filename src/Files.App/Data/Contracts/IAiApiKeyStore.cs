// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAiApiKeyStore
	{
		/// <summary>
		/// Gets a value that indicates whether the API key of the given service is stored in the credential vault.
		/// </summary>
		/// <param name="slot">The service the key belongs to.</param>
		bool IsPersisted(AiServiceSlot slot);

		/// <summary>
		/// Gets the API key of the given service.
		/// </summary>
		/// <param name="slot">The service the key belongs to.</param>
		string GetApiKey(AiServiceSlot slot);

		/// <summary>
		/// Sets the API key of the given service. An empty value clears the stored key.
		/// </summary>
		/// <param name="slot">The service the key belongs to.</param>
		/// <param name="key">The key to store.</param>
		void SetApiKey(AiServiceSlot slot, string key);
	}
}
