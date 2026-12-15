using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public record struct TwitchLine(TwitchLineKind kind, ChatMessage? Message = null, string Text = "")
{
	// The original positional record exposed this value separately from Text.
	public string inputText { get; set; } = Text;

	public TwitchLineKind Kind { get; set; } = kind;

	public ChatMessage? Message { get; set; } = Message;

	public string Text { get; set; } = Text;

	public void Deconstruct(out TwitchLineKind kind, out ChatMessage? message, out string text)
	{
		kind = Kind;
		message = Message;
		text = Text;
	}
}
