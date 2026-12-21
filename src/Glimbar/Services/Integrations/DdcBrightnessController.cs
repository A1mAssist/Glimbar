using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Services.Integrations;

internal sealed class DdcBrightnessController : IDisposable
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DdcMonitor
	{
		public nint _handle;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string _description;
	}

	public struct DdcMonitorCapabilities
	{
		public DdcMonitorCapabilities() { }

		public int Left = default;
		public int Top = default;
		public int Right = default;
		public int Bottom = default;
	}

	private delegate bool DdcMonitorEnumProc(nint monitor, nint deviceContext, ref DdcMonitorCapabilities bounds, nint callbackData);

	private readonly List<(string Screen, nint Handle, uint Min, uint Max)> _monitors = new List<(string, nint, uint, uint)>();

	private readonly object _syncRoot = new object();

	private bool _disposed;

	private const int _maxReadAttempts = 3;

	private const int _retryDelayMs = 60;

	public int GetMonitorCount()
	{
		lock (_syncRoot)
		{
			return _monitors.Count;
		}
	}

	public IReadOnlyList<string> GetScreenNames()
	{
		lock (_syncRoot)
		{
			List<string> list = new List<string>();
			list.AddRange(_monitors.Select(((string Screen, nint Handle, uint Min, uint Max) monitor) => monitor.Screen).Distinct(StringComparer.OrdinalIgnoreCase));
			return list.AsReadOnly();
		}
	}

	public static DdcBrightnessController Create()
	{
		DdcBrightnessController controller = new DdcBrightnessController();
		List<nint> displayHandles = new List<nint>();
		try
		{
			EnumDisplayMonitors(0, 0, delegate (nint monitorHandle, nint deviceContextHandle, ref DdcMonitorCapabilities monitorBounds, nint callbackData)
			{
				displayHandles.Add(monitorHandle);
				return true;
			}, 0);
			foreach (nint displayHandle in displayHandles)
			{
				if (!GetNumberOfPhysicalMonitorsFromHMONITOR(displayHandle, out var count) || count == 0)
				{
					continue;
				}
				DdcMonitor[] physicalMonitors = new DdcMonitor[count];
				if (!GetPhysicalMonitorsFromHMONITOR(displayHandle, count, physicalMonitors))
				{
					continue;
				}
				string screenName = Win32NativeApi.GetDeviceName(displayHandle);
				foreach (DdcMonitor monitor in physicalMonitors)
				{
					if (TryGetMonitorBrightness(monitor._handle, out var minimum, out _, out var maximum) && maximum > minimum)
					{
						controller._monitors.Add((screenName, monitor._handle, minimum, maximum));
					}
					else
					{
						DestroyPhysicalMonitor(monitor._handle);
					}
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("DDC/CI scan failed: " + exception.Message);
		}
		AppLogger.Log($"DDC/CI monitors with brightness: {controller._monitors.Count} ({string.Join(", ", controller.GetScreenNames())})");
		return controller;
	}

	public int? GetBrightness(string screen)
	{
		lock (_syncRoot)
		{
			if (_disposed)
			{
				return null;
			}
			foreach (var (screenName, handle, minimum, maximum) in _monitors)
			{
				if (ScreenNameEquals(screenName, screen))
				{
					if (!TryGetMonitorBrightness(handle, out _, out var current, out _))
					{
						return null;
					}
					return (int)Math.Round((double)(current - minimum) * 100.0 / (double)(maximum - minimum));
				}
			}
			return null;
		}
	}

	public bool SetBrightness(string screen, int percent)
	{
		bool applied = false;
		lock (_syncRoot)
		{
			if (_disposed)
			{
				return false;
			}
			foreach (var (screenName, handle, minimum, maximum) in _monitors)
			{
				if (!ScreenNameEquals(screenName, screen))
					continue;
				if (SetMonitorBrightness(handle, minimum + (uint)Math.Round((double)((maximum - minimum) * Math.Clamp(percent, 0, 100)) / 100.0)))
				{
					applied = true;
				}
				else
				{
					AppLogger.Log("DDC/CI brightness not set on " + screen);
				}
			}
		}
		return applied;
	}

	private static bool TryGetMonitorBrightness(nint monitor, out uint min, out uint current, out uint max)
	{
		int attempt = 1;
		while (true)
		{
			if (GetMonitorBrightness(monitor, out min, out current, out max))
			{
				return true;
			}
			if (attempt == _maxReadAttempts)
			{
				break;
			}
			Thread.Sleep(_retryDelayMs);
			attempt++;
		}
		return false;
	}

	private static bool ScreenNameEquals(string left, string right)
	{
		return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
	}

	public void Dispose()
	{
		lock (_syncRoot)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
			foreach (var item in _monitors)
			{
				DestroyPhysicalMonitor(item.Handle);
			}
			_monitors.Clear();
		}
	}

	[DllImport("user32.dll", EntryPoint = "EnumDisplayMonitors")]
	private static extern bool EnumDisplayMonitors(nint hdc, nint clip, DdcMonitorEnumProc callback, nint lParam);

	[DllImport("dxva2.dll", EntryPoint = "GetNumberOfPhysicalMonitorsFromHMONITOR", SetLastError = true)]
	private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint physicalMonitorCount);

	[DllImport("dxva2.dll", EntryPoint = "GetPhysicalMonitorsFromHMONITOR", SetLastError = true)]
	private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] DdcMonitor[] monitors);

	[DllImport("dxva2.dll", EntryPoint = "DestroyPhysicalMonitor", SetLastError = true)]
	private static extern bool DestroyPhysicalMonitor(nint monitor);

	[DllImport("dxva2.dll", EntryPoint = "GetMonitorBrightness", SetLastError = true)]
	private static extern bool GetMonitorBrightness(nint monitor, out uint min, out uint current, out uint max);

	[DllImport("dxva2.dll", EntryPoint = "SetMonitorBrightness", SetLastError = true)]
	private static extern bool SetMonitorBrightness(nint monitorHandle, uint brightness);
}
