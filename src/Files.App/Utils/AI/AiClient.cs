// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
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

	/// <summary>
	/// Defines constants that specify why an AI request failed.
	/// </summary>
	internal enum AiFailureKind
	{
		/// <summary>
		/// The request could not be sent, or its reply could not be read.
		/// </summary>
		RequestFailed,

		/// <summary>
		/// The service rejected the key, or the built-in quota is used up.
		/// </summary>
		Unauthorized,

		/// <summary>
		/// The service is rate limiting the requests.
		/// </summary>
		RateLimited,

		/// <summary>
		/// The built-in service is past its expiry day.
		/// </summary>
		Expired,

		/// <summary>
		/// The reply does not hold one result per requested item.
		/// </summary>
		ReplyMismatch,

		/// <summary>
		/// The service has no endpoint URL or model name.
		/// </summary>
		NotAvailable,
	}

	internal sealed class AiClientException(string message, AiFailureKind kind, Exception? innerException = null) : Exception(message, innerException)
	{
		public AiFailureKind Kind { get; } = kind;
	}

	internal sealed class AiClient : IAiClient
	{
		private const int MaxAttempts = 2;
		private const int MaxErrorBodyLength = 512;
		private const int MaxTokens = 4096;
		private const double Temperature = 0;
		private const string AnthropicVersion = "2023-06-01";

		private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);
		private static readonly AiThinkingOptions DisabledThinking = new("disabled");

		// A redirect is not followed, so that the API key header cannot reach another host.
		internal static readonly HttpClient SharedHttpClient = new(CreateSharedHandler()) { Timeout = TimeSpan.FromSeconds(60) };

		private readonly AiServiceConfig _config;
		private readonly HttpClient _httpClient;
		private readonly TimeSpan? _streamIdleTimeout;

		public AiClient(AiServiceConfig config, HttpClient httpClient, TimeSpan? streamIdleTimeout = null)
		{
			_config = config;
			_httpClient = httpClient;
			_streamIdleTimeout = streamIdleTimeout;
		}

		/// <inheritdoc/>
		public int MaxBatchSize => _config.Preset.MaxBatchSize;

		/// <inheritdoc/>
		public async Task<IReadOnlyList<string?>> TranslateNamesAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken)
		{
			string languageName = GetLanguageName(targetLanguage);

			if (_config.Preset.PromptStyle is AiPromptStyle.Delimited)
			{
				string delimitedReply = await SendAsync(AiPrompts.BuildDelimitedTranslation(languageName, names), cancellationToken);

				if (!AiReplyParser.TryParseDelimited(delimitedReply, names.Count, out var segments))
					throw new AiClientException("The AI reply did not contain one translation per item.", AiFailureKind.ReplyMismatch);

				return segments;
			}

			string reply = await SendAsync(AiPrompts.BuildJsonTranslation(languageName, names), cancellationToken);

			if (!AiReplyParser.TryParseBatchReply(reply, names.Count, out var items))
				throw new AiClientException("The AI reply could not be parsed.", AiFailureKind.RequestFailed);

			return [.. items.Select(item => item?.Translation)];
		}

		/// <inheritdoc/>
		public async Task<string> SummarizeFileAsync(AiFileDescriptor file, string targetLanguage, CancellationToken cancellationToken)
		{
			string reply = await SendAsync(AiPrompts.BuildFileSummary(GetLanguageName(targetLanguage), file), cancellationToken);

			if (!AiReplyParser.TryParseBatchReply(reply, 1, out var items))
				throw new AiClientException("The AI reply could not be parsed.", AiFailureKind.RequestFailed);

			return items[0]?.Summary ?? string.Empty;
		}

		/// <inheritdoc/>
		public Task TestAsync(string targetLanguage, CancellationToken cancellationToken)
			=> TranslateNamesAsync(["test"], targetLanguage, cancellationToken);

		/// <inheritdoc/>
		public IAsyncEnumerable<AiStreamItem> TranslateNamesStreamingAsync(IReadOnlyList<string> names, string targetLanguage, CancellationToken cancellationToken)
		{
			string languageName = GetLanguageName(targetLanguage);

			return StreamAsync(
				_config.Preset.PromptStyle is AiPromptStyle.Delimited
					? AiPrompts.BuildDelimitedTranslation(languageName, names)
					: AiPrompts.BuildJsonTranslation(languageName, names),
				AiReplyText.Translation,
				names.Count,
				cancellationToken);
		}

		/// <inheritdoc/>
		public IAsyncEnumerable<AiStreamItem> SummarizeFoldersStreamingAsync(IReadOnlyList<AiFolderDescriptor> folders, string targetLanguage, CancellationToken cancellationToken)
			=> StreamAsync(
				AiPrompts.BuildFolderSummary(GetLanguageName(targetLanguage), folders, _config.Preset.MaxFolderChildren),
				AiReplyText.Summary,
				folders.Count,
				cancellationToken);

		internal static HttpMessageHandler CreateSharedHandler()
			=> new HttpClientHandler { AllowAutoRedirect = false };

		private string GetLanguageName(string targetLanguage)
			=> AiLanguage.ToLanguageName(targetLanguage, _config.Preset.LanguageStyle);

		private static string BuildRequestUri(AiApiType type, string baseUrl)
		{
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
				throw new AiClientException("The AI endpoint URL is not a valid absolute URL.", AiFailureKind.NotAvailable);

			return requestUri;
		}

		private static string ExtractReply(AiApiType type, string response)
		{
			try
			{
				using var document = JsonDocument.Parse(response);
				var root = document.RootElement;

				if (root.ValueKind is not JsonValueKind.Object)
					throw new AiClientException("The AI response is not a JSON object.", AiFailureKind.RequestFailed);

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
			catch (JsonException ex)
			{
				throw new AiClientException("The AI response could not be read.", AiFailureKind.RequestFailed, ex);
			}

			throw new AiClientException("The AI response did not contain a reply.", AiFailureKind.RequestFailed);
		}

		private static async Task<string> ReadErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
		{
			string body = await response.Content.ReadAsStringAsync(cancellationToken);

			return body.Length > MaxErrorBodyLength ? body[..MaxErrorBodyLength] : body;
		}

		private static bool IsRetryable(HttpStatusCode statusCode)
			=> (int)statusCode >= 500 || statusCode is HttpStatusCode.TooManyRequests;

		private static AiFailureKind GetFailureKind(HttpStatusCode statusCode)
			=> statusCode switch
			{
				HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiFailureKind.Unauthorized,
				HttpStatusCode.TooManyRequests => AiFailureKind.RateLimited,
				_ => AiFailureKind.RequestFailed,
			};

		private string BuildBody(AiApiType type, IReadOnlyList<AiChatMessage> messages, bool withTuning, bool? stream = false)
		{
			AiRequestTuning tuning = _config.Preset.Tuning;
			AiThinkingOptions? thinking = withTuning && tuning.DisableThinking ? DisabledThinking : null;
			string? reasoningEffort = withTuning ? tuning.ReasoningEffort : null;

			if (type is AiApiType.AnthropicMessages)
			{
				string system = messages.FirstOrDefault(message => message.Role is "system")?.Content ?? string.Empty;
				var request = new AiAnthropicRequest(
					_config.ModelName,
					system,
					[.. messages.Where(message => message.Role is not "system")],
					MaxTokens,
					Temperature,
					Stream: stream,
					Thinking: thinking);

				return JsonSerializer.Serialize(request, AiJsonContext.Default.AiAnthropicRequest);
			}

			var chatRequest = new AiChatRequest(
				_config.ModelName,
				[.. messages],
				Temperature,
				MaxTokens,
				Stream: stream,
				Thinking: thinking,
				ReasoningEffort: reasoningEffort);

			return JsonSerializer.Serialize(chatRequest, AiJsonContext.Default.AiChatRequest);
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

		private async Task<string> SendAsync(IReadOnlyList<AiChatMessage> messages, CancellationToken cancellationToken)
		{
			// An expired built-in key must not reach the network.
			if (_config.IsExpired)
				throw new AiClientException("The built-in AI service expired.", AiFailureKind.Expired);

			if (string.IsNullOrWhiteSpace(_config.EndpointUrl) || string.IsNullOrWhiteSpace(_config.ModelName))
				throw new AiClientException("The AI endpoint URL and the model name must be set.", AiFailureKind.NotAvailable);

			AiApiType apiType = _config.Preset.ApiType;
			string requestUri = BuildRequestUri(apiType, _config.EndpointUrl);
			AiRequestTuning tuning = _config.Preset.Tuning;
			bool withTuning = tuning.DisableThinking || !string.IsNullOrEmpty(tuning.ReasoningEffort);

			// Only a retry counts as an attempt, so that sending the request again without its tuning does not use up the retry.
			int attempt = 1;

			while (true)
			{
				cancellationToken.ThrowIfCancellationRequested();

				// A response that is not sent again must not turn a failure while reading its body into a retry.
				bool isFinal = false;

				try
				{
					using var request = CreateRequest(apiType, requestUri, BuildBody(apiType, messages, withTuning), _config.ApiKey);
					using var response = await _httpClient.SendAsync(request, cancellationToken);

					if (response.IsSuccessStatusCode)
						return ExtractReply(apiType, await response.Content.ReadAsStringAsync(cancellationToken));

					if (response.StatusCode is HttpStatusCode.BadRequest && withTuning)
					{
						// A service that rejects the tuning fields still works without them.
						App.Logger?.LogWarning("The AI service rejected the request tuning; sending the request again without it.");
						withTuning = false;
						continue;
					}

					if (attempt < MaxAttempts && IsRetryable(response.StatusCode))
					{
						await Task.Delay(RetryDelay, cancellationToken);
						attempt++;
						continue;
					}

					isFinal = true;

					string errorBody = await ReadErrorBodyAsync(response, cancellationToken);
					App.Logger?.LogWarning("The AI request to {RequestUri} failed with status code {StatusCode}. Response: {ErrorBody}", requestUri, (int)response.StatusCode, errorBody);

					throw new AiClientException($"The AI request failed with status code {(int)response.StatusCode}.", GetFailureKind(response.StatusCode));
				}
				catch (HttpRequestException) when (attempt < MaxAttempts && !isFinal)
				{
					await Task.Delay(RetryDelay, cancellationToken);
					attempt++;
				}
				// A cancellation that the caller did not request is an HTTP timeout.
				catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < MaxAttempts && !isFinal)
				{
					await Task.Delay(RetryDelay, cancellationToken);
					attempt++;
				}
				catch (HttpRequestException ex)
				{
					throw new AiClientException("The AI request could not be sent.", AiFailureKind.RequestFailed, ex);
				}
				catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
				{
					throw new AiClientException("The AI request timed out.", AiFailureKind.RequestFailed, ex);
				}
			}
		}

		// The items of one request that streams its reply. A request is sent again only while no item has been handed out.
		private async IAsyncEnumerable<AiStreamItem> StreamAsync(IReadOnlyList<AiChatMessage> messages, AiReplyText text, int expectedCount, [EnumeratorCancellation] CancellationToken cancellationToken)
		{
			// An expired built-in key must not reach the network.
			if (_config.IsExpired)
				throw new AiClientException("The built-in AI service expired.", AiFailureKind.Expired);

			if (string.IsNullOrWhiteSpace(_config.EndpointUrl) || string.IsNullOrWhiteSpace(_config.ModelName))
				throw new AiClientException("The AI endpoint URL and the model name must be set.", AiFailureKind.NotAvailable);

			AiApiType apiType = _config.Preset.ApiType;
			string requestUri = BuildRequestUri(apiType, _config.EndpointUrl);
			AiRequestTuning tuning = _config.Preset.Tuning;
			bool withTuning = tuning.DisableThinking || !string.IsNullOrEmpty(tuning.ReasoningEffort);

			// A service that cannot stream is asked for the whole reply without the field, and one that rejects the field is asked again without it.
			bool? stream = _config.Preset.SupportsStreaming ? true : null;

			// Only a retry counts as an attempt, so that sending the request again without its tuning does not use up the retry.
			int attempt = 1;
			bool produced = false;

			while (true)
			{
				cancellationToken.ThrowIfCancellationRequested();

				using var request = CreateRequest(apiType, requestUri, BuildBody(apiType, messages, withTuning, stream), _config.ApiKey);

				HttpResponseMessage response;

				try
				{
					response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
				}
				catch (HttpRequestException) when (attempt < MaxAttempts)
				{
					await Task.Delay(RetryDelay, cancellationToken);
					attempt++;
					continue;
				}
				// A cancellation that the caller did not request is an HTTP timeout.
				catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < MaxAttempts)
				{
					await Task.Delay(RetryDelay, cancellationToken);
					attempt++;
					continue;
				}
				catch (HttpRequestException ex)
				{
					throw new AiClientException("The AI request could not be sent.", AiFailureKind.RequestFailed, ex);
				}
				catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
				{
					throw new AiClientException("The AI request timed out.", AiFailureKind.RequestFailed, ex);
				}

				bool sendAgain = false;

				try
				{
					if (!response.IsSuccessStatusCode)
					{
						string errorBody = await ReadErrorBodyAsync(response, cancellationToken);
						HttpStatusCode statusCode = response.StatusCode;

						// A service that rejects the fields it does not know still works without them. A rate limit and a failure
						// of the key or the address say nothing about the field, so they keep their own handling.
						bool dropsTuning = withTuning && statusCode is HttpStatusCode.BadRequest;
						bool dropsStream = stream is true && statusCode is (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);

						if (dropsTuning || dropsStream)
						{
							if (dropsTuning)
							{
								App.Logger?.LogWarning("The AI service rejected the request tuning; sending the request again without it.");
								withTuning = false;
							}

							if (dropsStream)
							{
								App.Logger?.LogWarning("The AI service rejected the streaming request; sending the request again without it.");
								stream = null;
							}

							sendAgain = true;
						}
						else if (attempt < MaxAttempts && IsRetryable(statusCode))
						{
							await Task.Delay(RetryDelay, cancellationToken);
							attempt++;
							sendAgain = true;
						}
						else
						{
							App.Logger?.LogWarning("The AI request to {RequestUri} failed with status code {StatusCode}. Response: {ErrorBody}", requestUri, (int)statusCode, errorBody);

							throw new AiClientException($"The AI request failed with status code {(int)statusCode}.", GetFailureKind(statusCode));
						}
					}
					else
					{
						// Pulling the items by hand keeps them out of the catch blocks that decide whether the request is sent again.
						await using var items = ReadItemsAsync(response, text, expectedCount, cancellationToken).GetAsyncEnumerator(cancellationToken);

						while (true)
						{
							AiStreamItem item;

							try
							{
								if (!await items.MoveNextAsync())
									break;

								item = items.Current;
							}
							// A reply that breaks before its first item may be asked for again.
							catch (Exception ex) when (!produced && attempt < MaxAttempts && IsTransportFailure(ex))
							{
								await Task.Delay(RetryDelay, cancellationToken);
								attempt++;
								sendAgain = true;
								break;
							}
							catch (Exception ex) when (IsTransportFailure(ex))
							{
								throw new AiClientException("The AI reply could not be read.", AiFailureKind.RequestFailed, ex);
							}

							produced = true;

							yield return item;
						}
					}
				}
				finally
				{
					// A reply that is not read to its end must not keep its response alive.
					response.Dispose();
				}

				if (!sendAgain)
					break;
			}
		}

		// The items of one reply, read from the stream the service answers with.
		private async IAsyncEnumerable<AiStreamItem> ReadItemsAsync(HttpResponseMessage response, AiReplyText text, int expectedCount, [EnumeratorCancellation] CancellationToken cancellationToken)
		{
			AiApiType apiType = _config.Preset.ApiType;
			bool delimited = _config.Preset.PromptStyle is AiPromptStyle.Delimited;

			if (IsEventStream(response))
			{
				var parser = delimited
					? AiIncrementalReplyParser.CreateDelimited(expectedCount)
					: AiIncrementalReplyParser.CreateJsonObjects(text, expectedCount);
				using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

				await foreach (var delta in AiSseReader.ReadTextDeltasAsync(stream, apiType, cancellationToken, _streamIdleTimeout))
					foreach (var item in parser.Feed(delta))
						yield return item;

				var completion = parser.Complete();

				foreach (var item in completion.Items)
					yield return item;

				if (!completion.IsValid)
					throw new AiClientException(
						delimited ? "The AI reply did not contain one translation per item." : "The AI reply could not be parsed.",
						delimited ? AiFailureKind.ReplyMismatch : AiFailureKind.RequestFailed);

				yield break;
			}

			// A service that answers without a stream sends its whole reply at once.
			string reply = ExtractReply(apiType, await ReadWholeReplyAsync(response, cancellationToken));

			if (delimited)
			{
				if (!AiReplyParser.TryParseDelimited(reply, expectedCount, out var segments))
					throw new AiClientException("The AI reply did not contain one translation per item.", AiFailureKind.ReplyMismatch);

				for (int index = 0; index < segments.Count; index++)
					yield return new AiStreamItem(index, segments[index]);

				yield break;
			}

			if (!AiReplyParser.TryParseBatchReply(reply, expectedCount, out var items))
				throw new AiClientException("The AI reply could not be parsed.", AiFailureKind.RequestFailed);

			for (int index = 0; index < items.Count; index++)
			{
				// An entry the reply leaves out is not an item.
				if (items[index] is not { } item)
					continue;

				string? value = text is AiReplyText.Summary ? item.Summary : item.Translation;

				yield return new AiStreamItem(index, value ?? string.Empty);
			}
		}

		private static bool IsEventStream(HttpResponseMessage response)
			=> response.Content.Headers.ContentType?.MediaType is { } mediaType
				&& mediaType.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase);

		// The reply of a request that is not streamed must keep arriving, so that a service that sends its headers and then stops does not hold the request open.
		private async Task<string> ReadWholeReplyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
		{
			using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
			using var reader = new SystemIO.StreamReader(stream, GetEncoding(response), detectEncodingFromByteOrderMarks: true);

			var text = new StringBuilder();
			char[] buffer = new char[4096];

			while (true)
			{
				// A reply that stops arriving is cancelled the way a caller cancels a request.
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
				timeout.CancelAfter(_streamIdleTimeout ?? AiSseReader.DefaultIdleTimeout);

				int read = await reader.ReadAsync(buffer.AsMemory(), timeout.Token);

				if (read is 0)
					return text.ToString();

				text.Append(buffer, 0, read);
			}
		}

		// The charset the reply is written in, which is UTF-8 when the service names none that can be read.
		private static Encoding GetEncoding(HttpResponseMessage response)
		{
			string? charSet = response.Content.Headers.ContentType?.CharSet;

			if (string.IsNullOrEmpty(charSet))
				return Encoding.UTF8;

			try
			{
				return Encoding.GetEncoding(charSet.Trim('"'));
			}
			catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
			{
				return Encoding.UTF8;
			}
		}

		// A stream that breaks before it ends is a failure of the connection, which a new request may get past.
		private static bool IsTransportFailure(Exception exception)
			=> exception is HttpRequestException or SystemIO.IOException;
	}
}
