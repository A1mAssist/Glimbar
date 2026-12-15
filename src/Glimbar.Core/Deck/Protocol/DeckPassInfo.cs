using System;

namespace Glimbar.Core.Deck.Protocol;

public record struct DeckPassInfo(string Key, string Kind, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
