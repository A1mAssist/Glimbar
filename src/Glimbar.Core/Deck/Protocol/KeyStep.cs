using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public sealed record KeyStep
{
	public KeyStepKind Kind { get; set; }

	public string Text { get; set; }

	public int Milliseconds { get; set; }

	public static readonly KeyStep Enter = new KeyStep(KeyStepKind.Enter, "");

	public static readonly KeyStep Escape = new KeyStep(KeyStepKind.Escape, "");

	public KeyStep(KeyStepKind kind, string text = "", int milliseconds = 0)
	{
		this.Kind = kind;
		this.Text = text;
		this.Milliseconds = milliseconds;

	}

	public static KeyStep TypeText(string text)
	{
		return new KeyStep(KeyStepKind.Type, text);
	}

	public static KeyStep Pause(int milliseconds)
	{
		return new KeyStep(KeyStepKind.Pause, "", milliseconds);
	}

	public void Deconstruct(out KeyStepKind kind, out string text, out int milliseconds)
	{
		kind = Kind;
		text = Text;
		milliseconds = Milliseconds;
	}
}
