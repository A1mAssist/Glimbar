using System;
using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

public sealed record YouTubePoll
{
	public IReadOnlyList<ChatMessage> Messages { get; set; }

	public string? Continuation { get; set; }

	public int TimeoutMs { get; set; }

	public IReadOnlyList<string> Deleted { get; set; }

	public static readonly YouTubePoll Empty = new YouTubePoll(Array.Empty<ChatMessage>(), null, 0, Array.Empty<string>());

	public YouTubePoll(IReadOnlyList<ChatMessage> messages, string? continuation, int timeoutMs, IReadOnlyList<string> deleted)
	{
		this.Messages = messages;
		this.Continuation = continuation;
		this.TimeoutMs = timeoutMs;
		this.Deleted = deleted;

	}

	public void Deconstruct(
		out IReadOnlyList<ChatMessage> messages,
		out string? continuation,
		out int timeoutMs,
		out IReadOnlyList<string> deleted)
	{
		messages = Messages;
		continuation = Continuation;
		timeoutMs = TimeoutMs;
		deleted = Deleted;
	}
}
