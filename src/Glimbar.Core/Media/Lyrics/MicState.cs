namespace Glimbar.Core.Media.Lyrics;

public record struct MicState(string Id, bool Muted, bool Software = false, string Device = "");
