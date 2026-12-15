using System;

namespace Glimbar.Rendering;

public record struct PhoneShareState(bool Active, string Url, bool[][] Modules, int Downloads, int Uploads, string Status = "", bool Receiving = false, bool ClipboardOnPhone = false)
{
	public static readonly PhoneShareState Empty = new PhoneShareState(false, "", Array.Empty<bool[]>(), 0, 0, "");
}
