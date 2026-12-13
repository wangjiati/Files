// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Files.App.Utils.AI
{
	internal sealed record AiChatRequest(
		string Model,
		AiChatMessage[] Messages,
		double Temperature,
		int MaxTokens,
		bool? Stream = null,
		AiThinkingOptions? Thinking = null,
		string? ReasoningEffort = null);

	internal sealed record AiAnthropicRequest(
		string Model,
		string System,
		AiChatMessage[] Messages,
		int MaxTokens,
		double Temperature,
		bool? Stream = null,
		AiThinkingOptions? Thinking = null);

	internal sealed record AiThinkingOptions(string Type);

	[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
	[JsonSerializable(typeof(AiChatRequest))]
	[JsonSerializable(typeof(AiAnthropicRequest))]
	[JsonSerializable(typeof(AiThinkingOptions))]
	[JsonSerializable(typeof(AiChatMessage))]
	[JsonSerializable(typeof(AiPromptItem[]))]
	internal sealed partial class AiJsonContext : JsonSerializerContext
	{
	}

	internal sealed class AiClientException(string message) : Exception(message)
	{
	}

	internal sealed class AiClient : IAiClient
	{
		private const int MaxAttempts = 2;
		private const int MaxErrorBodyLength = 512;
		private const int MaxTokens = 4096;
		private const double Temperature = 0;
		private const string AnthropicVersion = "2023-06-01";

		private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

		// A redirect is not followed, so that the API key header cannot reach another host.
		private static readonly HttpClient SharedHttpClient = new(CreateSharedHandler()) { Timeout = TimeSpan.FromSeconds(60) };

		private readonly IAiSettingsService _settings;
		private readonly IAiServiceResolver _resolver;
		private readonly HttpClient _httpClient;

		public AiClient(IAiSettingsService settings, IAiServiceResolver resolver)
			: this(settings, resolver, SharedHttpClient)
		{
		}

		internal AiClient(IAiSettingsService settings, IAiServiceResolver resolver, HttpClient httpClient)
		{
			_settings = settings;
			_resolver = resolver;
			_httpClient = httpClient;
		}

		/// <inheritdoc/>
		public async Task<IReadOnlyList<AiReplyItem?>> CompleteAsync(AiPromptKind kind, IReadOnlyList<AiPromptItem> items, CancellationToken cancellationToken)
		{
			AiServiceConfig config = _resolver.Resolve(AiServiceSlot.Translation);

			if (string.IsNullOrWhiteSpace(config.EndpointUrl) || string.IsNullOrWhiteSpace(config.ModelName))
				throw new AiClientException("The AI endpoint URL and the model name must be set.");

			AiApiType apiType = config.Preset.ApiType;
			string requestUri = BuildRequestUri(apiType, config.EndpointUrl);
			IReadOnlyList<AiChatMessage> messages = AiPrompts.BuildMessages(kind, GetLanguageName(config.Preset.LanguageStyle), items);
			string body = apiType is AiApiType.AnthropicMessages
				? BuildAnthropicBody(config.ModelName, messages)
				: BuildOpenAiBody(config.ModelName, messages);

			string response = await SendAsync(apiType, requestUri, body, config.ApiKey, cancellationToken);

			if (!AiReplyParser.TryParseBatchReply(ExtractReply(apiType, response), items.Count, out var result))
				throw new AiClientException("The AI reply could not be parsed.");

			return result;
		}

		private static string BuildRequestUri(AiApiType type, string baseUrl)
		{
			if (string.IsNullOrWhiteSpace(baseUrl))
				throw new AiClientException("The AI endpoint URL is not set.");

			string path = type is AiApiType.AnthropicMessages ? "/v1/messages" : "/chat/completions";
			string url = baseUrl.TrimEnd('/');
			string requestUri;

			if (url.EndsWith(path, StringComparison.OrdinalIgnoreCase))
				requestUri = url;
			// An Anthropic base URL that already ends with /v1 only needs the messages segment.
			else if (type is AiApiType.AnthropicMessages && url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
				requestUri = url + "/messages";
			else
				requestUri = url + path;

			if (!Uri.TryCreate(requestUri, UriKind.Absolute, out _))
				throw new AiClientException($"The AI endpoint URL '{baseUrl}' is not a valid absolute URL.");

			return requestUri;
		}

		private static string ExtractReply(AiApiType type, string response)
		{
			try
			{
				using var document = JsonDocument.Parse(response);
				var root = document.RootElement;

				if (root.ValueKind is not JsonValueKind.Object)
					throw new AiClientException("The AI response is not a JSON object.");

				if (type is AiApiType.AnthropicMessages)
				{
					if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind is JsonValueKind.Array)
					{
						foreach (var block in blocks.EnumerateArray())
						{
							if (block.ValueKind is not JsonValueKind.Object)
								continue;

							if (block.TryGetProperty("type", out var blockType) && blockType.ValueKind is JsonValueKind.String && blockType.GetString() is "text"
								&& block.TryGetProperty("text", out var text) && text.ValueKind is JsonValueKind.String)
							{
								return text.GetString()!;
							}
						}
					}
				}
				else if (root.TryGetProperty("choices", out var choices) && choices.ValueKind is JsonValueKind.Array && choices.GetArrayLength() > 0)
				{
					var choice = choices[0];

					if (choice.ValueKind is JsonValueKind.Object
						&& choice.TryGetProperty("message", out var message) && message.ValueKind is JsonValueKind.Object
						&& message.TryGetProperty("content", out var content) && content.ValueKind is JsonValueKind.String)
					{
						return content.GetString()!;
					}
				}
			}
			catch (JsonException)
			{
				throw new AiClientException("The AI response could not be read.");
			}

			throw new AiClientException("The AI response did not contain a reply.");
		}

		private static async Task<string> ReadErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
		{
			string body = await response.Content.ReadAsStringAsync(cancellationToken);

			return body.Length > MaxErrorBodyLength ? body[..MaxErrorBodyLength] : body;
		}

		private static bool IsRetryable(HttpStatusCode statusCode)
			=> (int)statusCode >= 500 || statusCode is HttpStatusCode.TooManyRequests;

		internal static HttpMessageHandler CreateSharedHandler()
			=> new HttpClientHandler { AllowAutoRedirect = false };

		private string GetLanguageName(AiLanguageStyle style)
			=> AiLanguage.ToLanguageName(_settings.ResolveTargetLanguage(), style);

		private static string BuildOpenAiBody(string modelName, IReadOnlyList<AiChatMessage> messages)
		{
			var request = new AiChatRequest(modelName, [.. messages], Temperature, MaxTokens);

			return JsonSerializer.Serialize(request, AiJsonContext.Default.AiChatRequest);
		}

		private static string BuildAnthropicBody(string modelName, IReadOnlyList<AiChatMessage> messages)
		{
			string system = messages.FirstOrDefault(message => message.Role is "system")?.Content ?? string.Empty;
			var request = new AiAnthropicRequest(modelName, system, [.. messages.Where(message => message.Role is not "system")], MaxTokens, Temperature);

			return JsonSerializer.Serialize(request, AiJsonContext.Default.AiAnthropicRequest);
		}

		private HttpRequestMessage CreateRequest(AiApiType type, string requestUri, string body, string apiKey)
		{
			var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
			{
				Content = new StringContent(body, Encoding.UTF8, "application/json"),
			};

			if (type is AiApiType.AnthropicMessages)
			{
				if (!string.IsNullOrEmpty(apiKey))
					request.Headers.Add("x-api-key", apiKey);

				request.Headers.Add("anthropic-version", AnthropicVersion);
			}
			else if (!string.IsNullOrEmpty(apiKey))
			{
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
			}

			return request;
		}

		private async Task<string> SendAsync(AiApiType type, string requestUri, string body, string apiKey, CancellationToken cancellationToken)
		{
			for (int attempt = 1; ; attempt++)
			{
				cancellationToken.ThrowIfCancellationRequested();

				// A response that is not sent again must not turn a failure while reading its body into a retry.
				bool isFinal = false;

				try
				{
					using var request = CreateRequest(type, requestUri, body, apiKey);
					using var response = await _httpClient.SendAsync(request, cancellationToken);

					if (response.IsSuccessStatusCode)
						return await response.Content.ReadAsStringAsync(cancellationToken);

					if (attempt < MaxAttempts && IsRetryable(response.StatusCode))
					{
						await Task.Delay(RetryDelay, cancellationToken);
						continue;
					}

					isFinal = true;

					string errorBody = await ReadErrorBodyAsync(response, cancellationToken);

					throw new AiClientException($"The AI request to {requestUri} failed with status code {(int)response.StatusCode}. Response: {errorBody}");
				}
				catch (HttpRequestException) when (attempt < MaxAttempts && !isFinal)
				{
					await Task.Delay(RetryDelay, cancellationToken);
				}
				// A cancellation that the caller did not request is an HTTP timeout.
				catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < MaxAttempts && !isFinal)
				{
					await Task.Delay(RetryDelay, cancellationToken);
				}
			}
		}
	}
}
