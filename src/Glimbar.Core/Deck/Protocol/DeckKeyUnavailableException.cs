using System;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckKeyUnavailableException : Exception
{
	public DeckKeyUnavailableException(string message, Exception? inner = null)
		: base(message, inner)
	{
	}
}
