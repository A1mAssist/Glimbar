namespace Glimbar.Core.Deck.Protocol;

public sealed record DeckPassAnswer
{
	public string? Pass { get; set; }

	public bool Refused { get; set; }

	public DeckPassAnswer(string? pass, bool refused)
	{
		this.Pass = pass;
		this.Refused = refused;

	}

	public void Deconstruct(out string? pass, out bool refused)
	{
		pass = Pass;
		refused = Refused;
	}
}
