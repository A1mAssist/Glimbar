using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct DevMode
{
	[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
	public string DeviceName;
	public ushort SpecVersion;
	public ushort DriverVersion;
	public ushort Size;
	public ushort DriverExtra;
	public uint Fields;
	public int PositionX;
	public int PositionY;
	public uint DisplayOrientation;
	public uint DisplayFixedOutput;
	public short Color;
	public short Duplex;
	public short YResolution;
	public short TrueTypeOption;
	public short Collate;
	[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
	public string FormName;
	public ushort LogPixels;
	public uint BitsPerPixel;
	public uint PixelWidth;
	public uint PixelHeight;
	public uint DisplayFlags;
	public uint DisplayFrequency;
	public uint ColorManagementMethod;
	public uint ColorManagementIntent;
	public uint MediaType;
	public uint DitherType;
	public uint Reserved1;
	public uint Reserved2;
	public uint PanningWidth;
	public uint PanningHeight;
}
