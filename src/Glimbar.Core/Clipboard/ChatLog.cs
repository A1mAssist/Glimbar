using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Clipboard;

public sealed record ChatLog
{
	public IReadOnlyList<ChatMessage> Messages { get; set; }

	public static readonly ChatLog Empty = new ChatLog(Array.Empty<ChatMessage>());

	public ChatLog(IReadOnlyList<ChatMessage> messages)
	{
		this.Messages = messages;

	}

	public ChatLog AppendIfNew(ChatMessage message, int maxMessages)
	{
		if (message.Id.Length > 0 && Messages.Any((ChatMessage existing) => existing.Platform == message.Platform && existing.Id == message.Id))
		{
			return this;
		}
		int skipCount = Math.Max(0, Messages.Count + 1 - maxMessages);
		List<ChatMessage> retained = new List<ChatMessage>();
		retained.AddRange(Messages.Skip(skipCount));
		retained.Add(message);
		return new ChatLog(retained.AsReadOnly());
	}

	public ChatLog RemoveWhere(Func<ChatMessage, bool> predicate)
	{
		if (!Messages.Any(predicate))
		{
			return this;
		}
		List<ChatMessage> list = new List<ChatMessage>();
		list.AddRange(from arg in Messages
					  where !predicate(arg)
					  select arg);
		return new ChatLog(list.AsReadOnly());
	}

	public void Deconstruct(out IReadOnlyList<ChatMessage> messages)
	{
		messages = Messages;
	}
}
