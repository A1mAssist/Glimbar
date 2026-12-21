using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Devices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

/// <summary>Reports removable volumes arriving, merged across the burst of device messages.</summary>
public sealed class UsbDeviceWatcher : IDisposable
{
	private const uint WmDeviceChange = 0x0219;
	private const int DbtDeviceArrival = 0x8000;
	private const int DbtDeviceRemoveComplete = 0x8004;
	private const int DbtDevTypVolume = 0x00000002;
	private const int DbtDevTypDeviceInterface = 0x00000005;
	private const uint DeviceNotifyWindowHandle = 0u;
	private const int DebounceMs = 900;

	private static readonly Guid VolumeInterfaceGuid = new Guid("53F5630D-B6BF-11D0-94F2-00A0C91EFB8B");

	private readonly MessageWindow _window;
	private readonly Timer _debounce;
	private nint _notification;
	private int _pendingMask;
	private int _pendingRemovedMask;
	private readonly HashSet<char> _removableLetters = new();
	private volatile bool _disposed;

	public event Action<string>? VolumeChanged;

	public UsbDeviceWatcher()
	{
		_debounce = new Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
		_window = new MessageWindow("USB volumes", OnDeviceMessage, Register, Unregister);
		_window.Start();
	}

	private void Register(nint hwnd)
	{
		var filter = new DeviceBroadcastInterface
		{
			Size = (uint)Marshal.SizeOf<DeviceBroadcastInterface>(),
			DeviceType = DbtDevTypDeviceInterface,
			ClassGuid = VolumeInterfaceGuid,
			Name = new char[255],
		};
		_notification = RegisterDeviceNotification(hwnd, ref filter, DeviceNotifyWindowHandle);
		if (_notification == 0)
			PlatformLog.Log($"USB: device notifications are limited ({Marshal.GetLastWin32Error()}); volume broadcasts still arrive");
	}

	private void Unregister(nint hwnd)
	{
		nint handle = Interlocked.Exchange(ref _notification, 0);
		if (handle != 0)
			UnregisterDeviceNotification(handle);
	}

	private void OnDeviceMessage(uint message, nint wParam, nint lParam)
	{
		if (_disposed || message != WmDeviceChange || lParam == 0)
			return;
		int change = (int)wParam;
		if (change != DbtDeviceArrival && change != DbtDeviceRemoveComplete)
			return;
		if (Marshal.ReadInt32(lParam, 4) != DbtDevTypVolume)
			return;
		int mask = Marshal.ReadInt32(lParam, 12);
		if (mask == 0)
			return;
		if (change == DbtDeviceArrival)
			Interlocked.Or(ref _pendingMask, mask);
		else
			Interlocked.Or(ref _pendingRemovedMask, mask);
		try
		{
			_debounce.Change(DebounceMs, Timeout.Infinite);
		}
		catch (ObjectDisposedException)
		{
		}
	}

	private void OnDebounceElapsed(object? state)
	{
		if (_disposed)
			return;
		int mask = Interlocked.Exchange(ref _pendingMask, 0);
		while (mask != 0)
		{
			int bit = 0;
			while ((mask & 1) == 0)
			{
				mask >>= 1;
				bit++;
			}
			mask >>= 1;
			char letter = (char)('A' + bit);
			try
			{
				var drive = new DriveInfo(letter.ToString());
				if (!drive.IsReady || drive.DriveType != DriveType.Removable)
					continue;
				_removableLetters.Add(letter);
				string fallback = GlimbarLocalization.Translate("USB drive");
				string text = UsbVolumeText.Format(string.IsNullOrWhiteSpace(drive.VolumeLabel) ? fallback : drive.VolumeLabel,
					letter, drive.TotalSize);
				VolumeChanged?.Invoke(text);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
			{
				PlatformLog.Log($"USB: drive {letter}: could not be read: {exception.Message}");
			}
		}
		int removed = Interlocked.Exchange(ref _pendingRemovedMask, 0);
		while (removed != 0)
		{
			int bit = 0;
			while ((removed & 1) == 0)
			{
				removed >>= 1;
				bit++;
			}
			removed >>= 1;
			char letter = (char)('A' + bit);
			if (!_removableLetters.Remove(letter))
				continue;
			string? systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
			char systemLetter = systemRoot is { Length: > 0 } ? char.ToUpperInvariant(systemRoot[0]) : '\0';
			if (char.ToUpperInvariant(letter) == systemLetter)
				continue;
			string name = $"{GlimbarLocalization.Translate("USB drive")} ({letter}:)";
			VolumeChanged?.Invoke(GlimbarLocalization.TranslateFormat("Removed {0}.", name));
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_debounce.Dispose();
		_window.Dispose();
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct DeviceBroadcastInterface
	{
		public uint Size;
		public uint DeviceType;
		public uint Reserved;
		public Guid ClassGuid;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 255)]
		public char[] Name;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterDeviceNotificationW", SetLastError = true)]
	private static extern nint RegisterDeviceNotification(nint recipient, ref DeviceBroadcastInterface filter, uint flags);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool UnregisterDeviceNotification(nint handle);
}
