namespace Glimbar.Core.Deck.Protocol;

public record struct HidppAnswer(byte Device, byte Feature, byte Function, byte SoftwareId, byte[] Params, bool IsError, byte ErrorCode);
