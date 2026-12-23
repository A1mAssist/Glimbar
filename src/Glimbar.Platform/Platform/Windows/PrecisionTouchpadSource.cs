using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Channels;
using System.Threading.Tasks;
using Glimbar.Core.Input;
using Glimbar.Platform.Interop;
using Microsoft.Win32;
using static Glimbar.Platform.Windows.PrecisionTouchpadHid;

namespace Glimbar.Platform.Windows;

internal sealed class PrecisionTouchpadSource : IDisposable
{
	private const uint WmInput = 0xFF, WmDeviceChange = 0xFE, WmTimer = 0x113;
	private const uint InputSink = 0x100, DeviceNotify = 0x2000, Remove = 1;
	private const uint RidInput = 0x10000003, TypeHid = 2;
	private const int TimerId = 1;
	private static readonly uint RegistrationSize = (uint)Marshal.SizeOf<Registration>();
	private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Header>();

	private readonly MessageWindow _window;
	private readonly Action<TouchpadGesture> _onGesture;
	private readonly Channel<TouchpadGesture> _events = Channel.CreateUnbounded<TouchpadGesture>(
		new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
	private readonly TouchpadGestureRecognizer _recognizer = new();
	private volatile bool _registered, _disposed;
	private byte[] _buffer = [];
	private nint? _device;
	private PrecisionTouchpadHid? _hid;
	private long _deadline;

	public PrecisionTouchpadSource(Action<TouchpadGesture> onGesture)
	{
		_onGesture = onGesture;
		_window = new MessageWindow("Precision touchpad", OnMessage, Register, Unregister);
	}

	// Raw Input cannot consume Windows' copy. Missing or custom assignments stay with Windows.
	internal static bool WindowsActionOff(int fingers, bool tap)
	{
		try
		{
			using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad");
			return key?.GetValue(GestureSetting(fingers, tap)) is 0;
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException) { return false; }
	}

	internal static string GestureSetting(int fingers, bool tap) =>
		(fingers == 3 ? "ThreeFinger" : "FourFinger") + (tap ? "TapEnabled" : "SlideEnabled");

	public bool Start()
	{
		if (_disposed) return false;
		if (_registered) return true;
		if (_window.Start() == 0 || !_registered)
		{
			Dispose();
			return false;
		}
		_ = DeliverAsync();
		return true;
	}

	// Keep callbacks ordered and off the raw-input thread, even when the UI is busy.
	private async Task DeliverAsync()
	{
		await foreach (var gesture in _events.Reader.ReadAllAsync())
		{
			if (_disposed)
				break;
			if (gesture.Phase == TouchpadPhase.Update && _events.Reader.TryPeek(out var next)
				&& next.Phase == TouchpadPhase.Update)
				continue;
			try { _onGesture(gesture); }
			catch (Exception error) { PlatformLog.Log($"Touchpad gesture handler failed: {error.Message}"); }
		}
	}

	private void Register(nint hwnd)
	{
		if (!TryGetOwner(out var owner) || owner.HasValue)
			return;
		var request = new Registration { Page = Digitizer, Usage = Touchpad, Flags = InputSink | DeviceNotify, Target = hwnd };
		_registered = RegisterRawInputDevices(in request, 1, RegistrationSize);
		if (!_registered)
			PlatformLog.Log($"Touchpad input unavailable ({Marshal.GetLastWin32Error()})");
	}

	private void Unregister(nint hwnd)
	{
		if (_registered && TryGetOwner(out var owner) && owner == hwnd)
		{
			var request = new Registration { Page = Digitizer, Usage = Touchpad, Flags = Remove };
			if (!RegisterRawInputDevices(in request, 1, RegistrationSize))
				PlatformLog.Log($"Touchpad removal failed ({Marshal.GetLastWin32Error()})");
		}
		_registered = false;
		Publish(_recognizer.Cancel());
		_events.Writer.TryComplete();
	}

	// Raw input registrations are process-wide. A null HWND is still an existing registration.
	private static bool TryGetOwner(out nint? owner)
	{
		owner = null;
		uint count = 0;
		if (GetRegisteredRawInputDevices(null, ref count, RegistrationSize) != 0)
			return false;
		if (count == 0)
			return true;
		var registrations = new Registration[count];
		uint read = GetRegisteredRawInputDevices(registrations, ref count, RegistrationSize);
		if (read == uint.MaxValue)
			return false;
		foreach (var item in registrations.AsSpan(0, (int)read))
		{
			if (item.Page == Digitizer && item.Usage is Touchpad or 0)
				owner = item.Target;
		}
		return true;
	}

	private void OnMessage(uint message, nint wParam, nint lParam)
	{
		if (!_registered || _disposed)
			return;
		if (message == WmDeviceChange && (_device == 0 || lParam == _device))
		{
			ResetDevice();
			return;
		}
		if (message != WmInput && (message != WmTimer || wParam != TimerId))
			return;
		long now = Environment.TickCount64;
		if (_deadline != 0 && now >= _deadline)
		{
			Publish(_recognizer.Cancel());
			StopTimer();
		}
		if (message != WmInput)
			return;
		try
		{
			if (!ReadInput(lParam, now))
				ResetDevice();
		}
		catch
		{
			ResetDevice();
			throw;
		}
	}

	private bool ReadInput(nint input, long now)
	{
		uint size = 0;
		if (GetRawInputData(input, RidInput, null, ref size, HeaderSize) != 0
			|| size < HeaderSize + 8 || size > 1_048_576)
			return false;
		if (_buffer.Length < size)
			_buffer = new byte[size];
		uint read = GetRawInputData(input, RidInput, _buffer, ref size, HeaderSize);
		return read == size && read <= _buffer.Length && ProcessPacket(_buffer.AsSpan(0, (int)read), now);
	}

	private bool ProcessPacket(ReadOnlySpan<byte> packet, long now)
	{
		if (packet.Length < HeaderSize + 8)
			return false;
		Header header = MemoryMarshal.Read<Header>(packet);
		if (header.Type != TypeHid)
			return true;
		ReadOnlySpan<byte> hid = packet[(int)HeaderSize..];
		int stride = BinaryPrimitives.ReadInt32LittleEndian(hid);
		int count = BinaryPrimitives.ReadInt32LittleEndian(hid[4..]);
		if (header.Size != packet.Length || stride <= 0 || count <= 0 || count > (hid.Length - 8) / stride)
			return false;
		if (_device != header.Device)
		{
			ResetDevice();
			_device = header.Device;
			_hid = PrecisionTouchpadHid.Open(header.Device, stride);
		}
		if (_hid == null)
			return true;
		bool received = false;
		for (int i = 0; i < count; i++)
		{
			var report = hid.Slice(8 + i * stride, stride);
			if (report[0] != _hid.ReportId)
				continue;
			received = true;
			Publish(_hid.Read(report, _recognizer));
		}
		if (!_recognizer.HasPendingInput)
			StopTimer();
		else if (received)
		{
			if (_deadline == 0 && SetTimer(_window.Handle, TimerId, TouchpadGestureRecognizer.TimeoutMs / 2, 0) == 0)
				return false;
			_deadline = now + TouchpadGestureRecognizer.TimeoutMs;
		}
		return true;
	}

	private void Publish(TouchpadGesture? gesture)
	{
		if (gesture.HasValue)
			_events.Writer.TryWrite(gesture.Value);
	}

	private void ResetDevice()
	{
		Publish(_recognizer.Cancel());
		StopTimer();
		_hid = null;
		_device = null;
	}

	private void StopTimer()
	{
		if (_deadline != 0)
			KillTimer(_window.Handle, TimerId);
		_deadline = 0;
	}

	public void Dispose()
	{
		_disposed = true;
		_window.Dispose();
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Registration
	{
		public ushort Page, Usage;
		public uint Flags;
		public nint Target;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Header
	{
		public uint Type, Size;
		public nint Device, WParam;
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterRawInputDevices(in Registration device, uint count, uint size);

	[DllImport("user32.dll")]
	private static extern uint GetRegisteredRawInputDevices([Out] Registration[]? devices, ref uint count, uint size);

	[DllImport("user32.dll")]
	private static extern uint GetRawInputData(nint input, uint command, [Out] byte[]? data, ref uint size, uint headerSize);

	[DllImport("user32.dll")]
	private static extern nuint SetTimer(nint hwnd, nuint id, uint delay, nint callback);

	[DllImport("user32.dll")]
	private static extern bool KillTimer(nint hwnd, nuint id);
}
