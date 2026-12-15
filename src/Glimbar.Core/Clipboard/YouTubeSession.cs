using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

public sealed record YouTubeSession
{
	public string Continuation { get; set; }

	public string ClientVersion { get; set; }

	public string ApiKey { get; set; }

	public IReadOnlyList<ChatMessage> Messages { get; set; }

	public YouTubeSession(string continuation, string clientVersion, string apiKey, IReadOnlyList<ChatMessage> messages)
	{
		this.Continuation = continuation;
		this.ClientVersion = clientVersion;
		this.ApiKey = apiKey;
		this.Messages = messages;

	}

	public void Deconstruct(
		out string continuation,
		out string clientVersion,
		out string apiKey,
		out IReadOnlyList<ChatMessage> messages)
	{
		continuation = Continuation;
		clientVersion = ClientVersion;
		apiKey = ApiKey;
		messages = Messages;
	}
}
