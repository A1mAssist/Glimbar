namespace Glimbar.Core.Deck.Protocol;

public record struct DeckPoll(DeckPollState State, string? Token = null);
