using System.IO;

namespace Glimbar.Core.Deck.Protocol;

public sealed class AdminWindowException : IOException
{
	public AdminWindowException()
		: base("An admin window is in front")
	{
	}
}
