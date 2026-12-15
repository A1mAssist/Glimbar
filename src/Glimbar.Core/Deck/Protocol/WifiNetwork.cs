namespace Glimbar.Core.Deck.Protocol;

public record struct WifiNetwork(string Name, int Signal, bool Secured, bool Connected, string Profile = "")
{
	public bool Saved => Profile.Length > 0;

	public bool JoinsAtOnce
	{
		get
		{
			if (!Saved)
			{
				return !Secured;
			}
			return true;
		}
	}
}
