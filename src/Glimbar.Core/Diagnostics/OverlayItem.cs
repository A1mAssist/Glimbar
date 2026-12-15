using System;

namespace Glimbar.Core.Diagnostics;

[Flags]
public enum OverlayItem
{
	None = 0,
	Fps = 1,
	Cpu = 2,
	Gpu = 4,
	Ram = 8,
	Network = 0x10,
	Clock = 0x20,
	Upload = 0x40,
	Frametime = 0x80,
	All = Fps | Cpu | Gpu | Ram | Network | Clock | Upload | Frametime
}
