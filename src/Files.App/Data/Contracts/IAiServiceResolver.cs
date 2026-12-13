// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;

namespace Files.App.Data.Contracts
{
	/// <summary>
	/// Defines constants that specify one of the two AI services.
	/// </summary>
	public enum AiServiceSlot
	{
		/// <summary>
		/// The service that translates item names.
		/// </summary>
		Translation,

		/// <summary>
		/// The service that summarizes folders and files.
		/// </summary>
		Summary,
	}

	/// <summary>
	/// Holds the settings one AI service sends its requests with.
	/// </summary>
	/// <param name="Preset">The preset the service is based on.</param>
	/// <param name="EndpointUrl">The base URL of the endpoint.</param>
	/// <param name="ModelName">The name of the model.</param>
	/// <param name="ApiKey">The API key, which is empty when the service needs none.</param>
	/// <param name="IsBuiltIn">A value that indicates whether the built-in key of the preset is used.</param>
	/// <param name="IsExpired">A value that indicates whether the built-in key is used and its expiry day has passed.</param>
	internal sealed record AiServiceConfig(
		AiServicePreset Preset,
		string EndpointUrl,
		string ModelName,
		string ApiKey,
		bool IsBuiltIn,
		bool IsExpired);

	internal interface IAiServiceResolver
	{
		/// <summary>
		/// Gets the preset of the given service slot, without reading its key.
		/// </summary>
		/// <param name="slot">The service slot to read.</param>
		AiServicePreset GetPreset(AiServiceSlot slot);

		/// <summary>
		/// Resolves the settings of the given service slot.
		/// </summary>
		/// <param name="slot">The service slot to resolve.</param>
		AiServiceConfig Resolve(AiServiceSlot slot);

		/// <summary>
		/// Gets a value that indicates whether the given service slot can send requests: the built-in mode can while its preset has built-in values, and a custom service needs an endpoint URL and a model name.
		/// </summary>
		/// <param name="slot">The service slot to check.</param>
		bool IsAvailable(AiServiceSlot slot);
	}
}
