using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

// PdhGetFormattedCounterArray stores the name and its formatted double in one entry.
[StructLayout(LayoutKind.Sequential)]
internal struct PdhCounterEntry
{
	public nint Name;
	public PdhDoubleValue Value;
}
