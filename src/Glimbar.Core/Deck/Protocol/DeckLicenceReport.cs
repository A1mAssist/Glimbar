namespace Glimbar.Core.Deck.Protocol;

public sealed record DeckLicenceReport
{
	public DeckLicenceState State { get; set; }

	public string? Pass { get; set; }

	public string? Bind { get; set; }

	public static readonly DeckLicenceReport Default = new DeckLicenceReport(DeckLicenceState.None);

	public DeckLicenceReport(DeckLicenceState state, string? pass = null, string? bind = null)
	{
		this.State = state;
		this.Pass = pass;
		this.Bind = bind;

	}

	public void Deconstruct(out DeckLicenceState state, out string? pass, out string? bind)
	{
		state = State;
		pass = Pass;
		bind = Bind;
	}
}
