using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public record struct RazerAnswer(RazerStatus Status, byte Class, byte Id, byte[] Arguments);
