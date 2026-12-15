using System.Collections.Generic;

namespace Glimbar.Core.UiSupport;

public sealed record PhonePageExtras
{
	public string PcName { get; set; }

	public string AccentHex { get; set; }

	public IReadOnlyList<string>? Clips { get; set; }

	public static readonly PhonePageExtras Empty = new();

	public PhonePageExtras(string pcName = "", string accentHex = "", IReadOnlyList<string>? clips = null)
	{
		PcName = pcName;
		AccentHex = accentHex;
		Clips = clips;
	}

	public void Deconstruct(out string pcName, out string accentHex, out IReadOnlyList<string>? clips)
	{
		pcName = PcName;
		accentHex = AccentHex;
		clips = Clips;
	}
}
