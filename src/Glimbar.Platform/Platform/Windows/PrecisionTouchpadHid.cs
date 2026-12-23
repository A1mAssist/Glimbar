using System;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Input;

namespace Glimbar.Platform.Windows;

// Resolve the HID descriptor once. Report offsets, link collections and units differ across pads.
internal sealed class PrecisionTouchpadHid
{
	internal const ushort Digitizer = 0x0D, Touchpad = 0x05;
	private const ushort Desktop = 0x01, Button = 0x09;
	private const ushort Tip = 0x42, Confidence = 0x47, ContactId = 0x51, Count = 0x54, Scan = 0x56;
	private const ushort X = 0x30, Y = 0x31;
	private const int HidSuccess = 0x110000;
	private const uint PreparsedData = 0x20000005, DeviceInfo = 0x2000000B;

	private readonly byte[] _descriptor;
	public byte ReportId { get; }
	private readonly int _count, _scan;
	private readonly int[] _buttons;
	private readonly Finger[] _fingers;
	private readonly Data[] _data;
	private readonly uint[] _values;

	private readonly record struct Finger(int Id, int Tip, int Confidence, Axis X, Axis Y);
	private readonly record struct Axis(int Index, int Minimum, int Maximum, double Scale, int Shift)
	{
		public double Read(uint[] values)
		{
			int value = (int)(values[Index] << Shift) >> Shift;
			return value >= Minimum && value <= Maximum ? (value - (double)Minimum) * Scale : double.NaN;
		}
	}

	private PrecisionTouchpadHid(byte[] descriptor, byte reportId, int count, int scan, int[] buttons,
		Finger[] fingers, int indices)
	{
		_descriptor = descriptor;
		ReportId = reportId;
		_count = count;
		_scan = scan;
		_buttons = buttons;
		_fingers = fingers;
		_data = new Data[indices];
		_values = new uint[indices];
	}

	public static PrecisionTouchpadHid? Open(nint device, int reportSize)
	{
		if (device == 0)
			device = FindSingleTouchpad();
		uint size = 0;
		if (device == 0 || GetRawInputDeviceInfoW(device, PreparsedData, null, ref size) != 0 || size is 0 or > 1_048_576)
			return null;
		byte[] descriptor = new byte[size];
		if (GetRawInputDeviceInfoW(device, PreparsedData, descriptor, ref size) != descriptor.Length
			|| HidP_GetCaps(descriptor, out var caps) != HidSuccess || caps.Page != Digitizer || caps.Usage != Touchpad
			|| caps.ReportLength != reportSize || caps.Indices == 0)
			return null;

		var values = new Field[caps.Values];
		var buttons = new Field[caps.Buttons];
		if (HidP_GetValueCaps(0, values, ref caps.Values, descriptor) != HidSuccess
			|| HidP_GetButtonCaps(0, buttons, ref caps.Buttons, descriptor) != HidSuccess)
			return null;
		var count = values.FirstOrDefault(field => field.Contains(Digitizer, Count));
		if (count.Page == 0)
			return null;
		Field Find(Field[] fields, ushort link, ushort page, ushort usage) => fields.FirstOrDefault(field =>
			field.ReportId == count.ReportId && field.Link == link && field.Contains(page, usage));

		var scan = Find(values, count.Link, Digitizer, Scan);
		var fingers = values.Where(field => field.ReportId == count.ReportId && field.Contains(Digitizer, ContactId))
			.OrderBy(field => field.DataIndex).Select(id => new Finger(id.Index(ContactId),
				Find(buttons, id.Link, Digitizer, Tip).Index(Tip),
				Find(buttons, id.Link, Digitizer, Confidence).Index(Confidence),
				Find(values, id.Link, Desktop, X).Axis(X), Find(values, id.Link, Desktop, Y).Axis(Y))).ToArray();
		if (scan.Page == 0 || fingers.Length is 0 or > 5 || fingers.Any(f => f.Tip < 0 || f.Confidence < 0
			|| f.X.Scale <= 0 || f.Y.Scale <= 0))
			return null;
		var clicks = new ushort[] { 1, 2, 3 }.Select(usage => Find(buttons, 0, Button, usage).Index(usage))
			.Where(index => index >= 0).ToArray();
		return new(descriptor, count.ReportId, count.Index(Count), scan.Index(Scan), clicks, fingers, caps.Indices);
	}

	// Windows can omit hDevice for a precision touchpad. Never guess between multiple pads.
	private static nint FindSingleTouchpad()
	{
		uint count = 0, size = (uint)Marshal.SizeOf<Device>();
		if (GetRawInputDeviceList(null, ref count, size) != 0 || count == 0)
			return 0;
		var devices = new Device[count];
		uint read = GetRawInputDeviceList(devices, ref count, size);
		if (read == uint.MaxValue)
			return 0;
		nint result = 0;
		foreach (var device in devices.AsSpan(0, (int)read))
		{
			if (device.Type != 2)
				continue;
			uint length = (uint)Marshal.SizeOf<Info>();
			var info = new Info { Size = length };
			if (GetRawInputDeviceInfoW(device.Handle, DeviceInfo, ref info, ref length) == uint.MaxValue
				|| info.Page != Digitizer || info.Usage != Touchpad)
				continue;
			if (result != 0)
				return 0;
			result = device.Handle;
		}
		return result;
	}

	public TouchpadGesture? Read(ReadOnlySpan<byte> report, TouchpadGestureRecognizer recognizer)
	{
		uint length = (uint)_data.Length;
		if (HidP_GetData(0, _data, ref length, _descriptor, in report[0], (uint)report.Length) != HidSuccess)
			return recognizer.Cancel();
		// HidP_GetData omits buttons that are up. Never carry a tip or confidence bit across reports.
		Array.Clear(_values);
		foreach (var item in _data.AsSpan(0, (int)length))
			_values[item.Index] = item.Value;
		bool pressed = false;
		foreach (int button in _buttons)
			pressed |= (byte)_values[button] != 0;
		Span<TouchpadContact> slots = stackalloc TouchpadContact[_fingers.Length];
		for (int i = 0; i < _fingers.Length; i++)
		{
			var f = _fingers[i];
			slots[i] = new(_values[f.Id], f.X.Read(_values), f.Y.Read(_values),
				(byte)_values[f.Tip] != 0, (byte)_values[f.Confidence] != 0);
		}
		return recognizer.ProcessReport((ushort)_values[_scan], (int)_values[_count], slots, pressed);
	}

	[StructLayout(LayoutKind.Explicit, Size = 64)]
	private struct Caps
	{
		[FieldOffset(0)] public ushort Usage;
		[FieldOffset(2)] public ushort Page;
		[FieldOffset(4)] public ushort ReportLength;
		[FieldOffset(46)] public ushort Buttons;
		[FieldOffset(48)] public ushort Values;
		[FieldOffset(50)] public ushort Indices;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Device
	{
		public nint Handle;
		public uint Type;
	}

	[StructLayout(LayoutKind.Explicit, Size = 32)]
	private struct Info
	{
		[FieldOffset(0)] public uint Size;
		[FieldOffset(20)] public ushort Page;
		[FieldOffset(22)] public ushort Usage;
	}

	// HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS share the header and range union; only axes use the middle.
	[StructLayout(LayoutKind.Explicit, Size = 72)]
	private struct Field
	{
		[FieldOffset(0)] public ushort Page;
		[FieldOffset(2)] public byte ReportId;
		[FieldOffset(6)] public ushort Link;
		[FieldOffset(12)] public byte IsRange;
		[FieldOffset(18)] public ushort BitSize;
		[FieldOffset(32)] public uint UnitsExp;
		[FieldOffset(36)] public uint Units;
		[FieldOffset(40)] public int LogicalMin;
		[FieldOffset(44)] public int LogicalMax;
		[FieldOffset(48)] public int PhysicalMin;
		[FieldOffset(52)] public int PhysicalMax;
		[FieldOffset(56)] public ushort Usage;
		[FieldOffset(58)] public ushort UsageMax;
		[FieldOffset(68)] public ushort DataIndex;

		public bool Contains(ushort page, ushort usage) => Page == page && (Usage == usage
			|| (IsRange != 0 && Usage < usage && usage <= UsageMax));

		public int Index(ushort usage) => Page == 0 ? -1 : DataIndex + usage - Usage;

		public Axis Axis(ushort usage)
		{
			if (LogicalMax <= LogicalMin || BitSize is 0 or > 32)
				return default;
			// HID encodes the signed decimal exponent in the low nibble (e.g. 0xE = -2).
			int exponent = (int)(UnitsExp << 28) >> 28;
			double unit = Units switch { 0x11 => 10, 0x13 => 25.4, _ => 0 };
			double mm = (PhysicalMax - (double)PhysicalMin) * unit * Math.Pow(10, exponent);
			// shortcut: estimate a laptop pad only for invalid firmware dimensions; calibrate unusual sizes separately.
			if (mm is < 20 or > 500)
				mm = usage == X ? 110 : 65;
			return new(Index(usage), LogicalMin, LogicalMax, mm / (LogicalMax - (double)LogicalMin),
				LogicalMin < 0 ? 32 - BitSize : 0);
		}
	}

	[StructLayout(LayoutKind.Explicit, Size = 8)]
	private struct Data
	{
		[FieldOffset(0)] public ushort Index;
		[FieldOffset(4)] public uint Value;
	}

	[DllImport("user32.dll")]
	private static extern uint GetRawInputDeviceInfoW(nint device, uint command, [Out] byte[]? buffer, ref uint size);

	[DllImport("user32.dll")]
	private static extern uint GetRawInputDeviceInfoW(nint device, uint command, ref Info info, ref uint size);

	[DllImport("user32.dll")]
	private static extern uint GetRawInputDeviceList([Out] Device[]? devices, ref uint count, uint size);

	[DllImport("hid.dll")]
	private static extern int HidP_GetCaps(byte[] data, out Caps caps);

	[DllImport("hid.dll")]
	private static extern int HidP_GetValueCaps(int type, [Out] Field[] fields, ref ushort length, byte[] data);

	[DllImport("hid.dll")]
	private static extern int HidP_GetButtonCaps(int type, [Out] Field[] fields, ref ushort length, byte[] data);

	[DllImport("hid.dll")]
	private static extern int HidP_GetData(int type, [Out] Data[] items, ref uint length, byte[] data, in byte report, uint size);
}
