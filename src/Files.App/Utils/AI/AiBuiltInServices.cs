// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Holds the built-in sample services.
	/// </summary>
	/// <remarks>
	/// The keys are public one-time free keys that ship with the binary, so they are rotated as soon as they are abused.
	/// They are only sent to the endpoint and the models below, never to a value the user entered.
	/// </remarks>
	internal static class AiBuiltInServices
	{
		public const string EndpointUrl = "https://tokenhub.tencentmaas.com/v1";

		public const string TranslationModel = "hy-mt3-plus";

		public const string SummaryModel = "hy4-flash";

		public const string TranslationApiKey = "sk-hqThImOrQgNCP4BO3WvzYZfNSFAeTLECwRoJoNHkGHSmiFNY";

		public const string SummaryApiKey = "sk-NalxMzlj0PPvFtvjXFy0hoBu8Z3pFoBWP8Abh0hcRokiGPN2";

		public static readonly DateOnly ExpiresOn = new(2027, 12, 13);
	}
}
