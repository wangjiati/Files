// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;

namespace Files.App.Data.Contracts
{
	internal interface IAiClient
	{
		/// <summary>
		/// Sends the items to the AI provider and returns one reply item per input item.
		/// </summary>
		Task<IReadOnlyList<AiReplyItem?>> CompleteAsync(AiPromptKind kind, IReadOnlyList<AiPromptItem> items, CancellationToken cancellationToken);
	}
}
