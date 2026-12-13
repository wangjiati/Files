// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.AI
{
	/// <summary>
	/// Holds one item of a reply that arrives as a stream.
	/// </summary>
	/// <param name="Index">The index of the requested item the text belongs to.</param>
	/// <param name="Text">The text of the item.</param>
	internal sealed record AiStreamItem(int Index, string Text);

	/// <summary>
	/// Holds what a reply left when its last piece arrived.
	/// </summary>
	/// <param name="Items">The items that arrived with the last piece.</param>
	/// <param name="IsValid">A value that indicates whether the reply can be read as the requested items.</param>
	internal sealed record AiStreamCompletion(IReadOnlyList<AiStreamItem> Items, bool IsValid);

	/// <summary>
	/// Defines which property of a JSON reply item holds the text of a stream.
	/// </summary>
	internal enum AiReplyText
	{
		/// <summary>
		/// The <c>t</c> property, which holds a translation.
		/// </summary>
		Translation,

		/// <summary>
		/// The <c>s</c> property, which holds a summary.
		/// </summary>
		Summary,
	}

	/// <summary>
	/// Turns the pieces of a reply that arrives as a stream into items, one at a time.
	/// </summary>
	internal sealed class AiIncrementalReplyParser
	{
		private readonly AiPromptStyle _style;
		private readonly string _textProperty;
		private readonly int _expectedCount;
		private readonly bool[] _taken;

		// The text that has arrived and is not an item yet.
		private string _buffer = string.Empty;

		// A delimited reply.
		private bool _separatorSeen;
		private bool _started;
		private int _pendingEmpties;
		private int _count;

		// A reply of JSON objects.
		private int _scanIndex;
		private bool _inArray;
		private bool _finished;
		private int _objects;
		private int _objectStart = -1;
		private int _depth;
		private bool _inString;
		private bool _escaped;

		private AiIncrementalReplyParser(AiPromptStyle style, AiReplyText text, int expectedCount)
		{
			_style = style;
			_textProperty = text is AiReplyText.Summary ? "s" : "t";
			_expectedCount = expectedCount;
			_taken = new bool[expectedCount];
		}

		/// <summary>
		/// Creates a parser for a reply whose items are separated by the delimiter.
		/// </summary>
		/// <param name="expectedCount">The number of requested items.</param>
		public static AiIncrementalReplyParser CreateDelimited(int expectedCount)
			=> new(AiPromptStyle.Delimited, AiReplyText.Translation, expectedCount);

		/// <summary>
		/// Creates a parser for a reply that holds one JSON object per item.
		/// </summary>
		/// <param name="text">The property of an item that holds the text.</param>
		/// <param name="expectedCount">The number of requested items.</param>
		public static AiIncrementalReplyParser CreateJsonObjects(AiReplyText text, int expectedCount)
			=> new(AiPromptStyle.JsonObjects, text, expectedCount);

		/// <summary>
		/// Adds one piece of the reply and returns the items it completed.
		/// </summary>
		/// <param name="chunk">The piece of the reply that arrived.</param>
		public IReadOnlyList<AiStreamItem> Feed(string chunk)
		{
			if (string.IsNullOrEmpty(chunk))
				return [];

			_buffer += chunk;

			return _style is AiPromptStyle.Delimited ? FeedDelimited() : FeedJsonObjects();
		}

		/// <summary>
		/// Ends the reply and returns the items its last piece completed.
		/// </summary>
		public AiStreamCompletion Complete()
			=> _style is AiPromptStyle.Delimited ? CompleteDelimited() : new AiStreamCompletion([], _inArray);

		private IReadOnlyList<AiStreamItem> FeedDelimited()
		{
			var items = new List<AiStreamItem>();

			while (true)
			{
				int index = _buffer.IndexOf(AiPrompts.Separator, StringComparison.Ordinal);

				if (index < 0)
					break;

				string segment = _buffer[..index];
				_buffer = _buffer[(index + AiPrompts.Separator.Length)..];

				// Text on the lines before the first item is prose the prompt asked not to send.
				if (!_separatorSeen)
				{
					segment = segment[(segment.LastIndexOf('\n') + 1)..];
					_separatorSeen = true;
				}

				AddSegment(segment, items);
			}

			return items;
		}

		private void AddSegment(string segment, List<AiStreamItem> items)
		{
			segment = segment.Trim();

			if (segment.Length is 0)
			{
				// An empty segment before the first item is not an item, and one that no segment follows is not either.
				if (_started)
					_pendingEmpties++;

				return;
			}

			_started = true;

			// The empty segments that a segment follows are items of their own.
			while (_pendingEmpties > 0)
			{
				_pendingEmpties--;
				AddItem(string.Empty, items);
			}

			AddItem(segment, items);
		}

		private void AddItem(string text, List<AiStreamItem> items)
		{
			int index = _count++;

			// An item beyond the requested ones cannot be written back.
			if (index < _expectedCount)
				items.Add(new AiStreamItem(index, text));
		}

		private AiStreamCompletion CompleteDelimited()
		{
			string tail = _buffer;
			_buffer = string.Empty;

			// Text on the lines after the last item is prose the prompt asked not to send.
			int lineEnd = tail.IndexOf('\n');

			if (_separatorSeen && lineEnd >= 0)
				tail = tail[..lineEnd];

			var items = new List<AiStreamItem>();
			AddSegment(tail, items);

			// The empty segments that no segment follows are not items.
			_pendingEmpties = 0;

			return new AiStreamCompletion(items, _count == _expectedCount);
		}

		private IReadOnlyList<AiStreamItem> FeedJsonObjects()
		{
			if (_finished)
				return [];

			var items = new List<AiStreamItem>();
			int index = _scanIndex;

			while (index < _buffer.Length)
			{
				char current = _buffer[index];

				if (!_inArray)
				{
					// Text before the array is prose the prompt asked not to send.
					if (current is '[')
						_inArray = true;

					index++;
					continue;
				}

				if (_objectStart < 0)
				{
					if (current is '{')
					{
						_objectStart = index;
						_depth = 1;
						_inString = false;
						_escaped = false;
					}
					else if (current is ']' && _objects > 0)
					{
						// Brackets that hold no object belong to the prose around the array.
						_finished = true;
						break;
					}

					index++;
					continue;
				}

				if (_inString)
				{
					if (_escaped)
						_escaped = false;
					else if (current is '\\')
						_escaped = true;
					else if (current is '"')
						_inString = false;

					index++;
					continue;
				}

				if (current is '"')
				{
					_inString = true;
				}
				else if (current is '{')
				{
					_depth++;
				}
				else if (current is '}')
				{
					_depth--;

					if (_depth is 0)
					{
						string json = _buffer[_objectStart..(index + 1)];

						// The items that are read stay out of the buffer, so that a long reply does not pile up.
						_buffer = _buffer[(index + 1)..];
						_objectStart = -1;
						_objects++;
						index = 0;

						if (TryReadItem(json) is { } item)
							items.Add(item);

						continue;
					}
				}

				index++;
			}

			_scanIndex = index;

			return items;
		}

		private AiStreamItem? TryReadItem(string json)
		{
			try
			{
				using var document = JsonDocument.Parse(json);
				var element = document.RootElement;

				if (element.ValueKind is not JsonValueKind.Object)
					return null;

				if (!element.TryGetProperty("i", out var indexElement) || !indexElement.TryGetInt32(out int index))
					return null;

				// Out of range and duplicate indexes leave their slot empty.
				if (index < 0 || index >= _expectedCount || _taken[index])
					return null;

				_taken[index] = true;

				string text = element.TryGetProperty(_textProperty, out var textElement) && textElement.ValueKind is JsonValueKind.String
					? textElement.GetString() ?? string.Empty
					: string.Empty;

				return new AiStreamItem(index, text);
			}
			catch (JsonException)
			{
				// An object the service did not write as JSON is skipped, so that the items around it still arrive.
				return null;
			}
		}
	}
}
