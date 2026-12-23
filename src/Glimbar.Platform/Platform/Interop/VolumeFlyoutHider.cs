using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Windowing;
using NAudio.CoreAudioApi;
using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Interop;

internal sealed class VolumeFlyoutHider : IDisposable
{
	private static class VolumeState
	{
		public static (float Level, bool Muted)? CaptureOutputVolume()
		{
			try
			{
				using MMDeviceEnumerator deviceEnumerator = new MMDeviceEnumerator();
				using MMDevice outputDevice = deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
				return (outputDevice.AudioEndpointVolume.MasterVolumeLevelScalar, outputDevice.AudioEndpointVolume.Mute);
			}
			catch (Exception exception) when (exception is COMException || exception is InvalidOperationException)
			{
				return null;
			}
		}

		public static void RestoreOutputVolume((float Level, bool Muted) was)
		{
			try
			{
				using MMDeviceEnumerator deviceEnumerator = new MMDeviceEnumerator();
				using MMDevice outputDevice = deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
				AudioEndpointVolume audioEndpointVolume = outputDevice.AudioEndpointVolume;
				if (Math.Abs(audioEndpointVolume.MasterVolumeLevelScalar - was.Level) > 0.001f)
				{
					(audioEndpointVolume.MasterVolumeLevelScalar, _) = was;
				}
				if (audioEndpointVolume.Mute != was.Muted)
				{
					audioEndpointVolume.Mute = was.Muted;
				}
			}
			catch (Exception exception) when (exception is COMException || exception is InvalidOperationException)
			{
				PlatformLog.Log("Native volume flyout probe: the speakers' level could not be put back: " + exception.Message);
			}
		}
	}

	private struct WindowPlacement
	{
		public int Size;

		public int Flags;

		public int ShowCommand;

		public PixelPoint MinPosition;

		public PixelPoint MaxPosition;

		public NativeRect NormalBounds;
	}

	private const int HideWindow = 0;

	private const int MinimizeWindow = 6;

	private const int RestoreWindow = 9;

	private const int ShowMinimizedNoActivate = 7;

	private const int SetMinPosition = 1;

	private const int AsyncWindowPlacement = 4;

	private const byte VolumeUpKey = 175;

	private const byte VolumeDownKey = 174;

	private const uint KeyReleased = 2u;

	private const int ExtendedStyle = -20;

	private const int Topmost = 8;

	private const int NoActivate = 134217728;

	private const uint FlyoutBand = 18u;
	private const string XamlHost = "XamlExplorerHostIslandWindow";

	private const int MaxFlyoutWidth = 1200;

	private const int MaxFlyoutHeight = 400;

	private const double ScanIntervalSeconds = 2.0;

	private readonly object _gate = new object();

	private readonly List<(nint Window, bool Xaml)> _flyouts = new List<(nint, bool)>();

	private bool _enabled;

	private long _lastScanAt;

	private bool _searchLogged;

	private bool _visibleParkingLogged;

	private bool _parkingFailureLogged;

	private uint _explorerProcessId;

	private uint? _lastProbedExplorerId;

	private int _failedScans;

	private volatile bool _hasFlyout;

	private volatile bool _probing;

	private static bool _windowBandUnavailable;

	public bool IsProbing()
	{
		return _probing;
	}

	public bool HasFlyout()
	{
		return _hasFlyout;
	}

	public bool TryEnableHiding()
	{
		bool shouldProbe;
		lock (_gate)
		{
			_enabled = true;
			uint explorerId = GetExplorerProcessId();
			if (explorerId != _explorerProcessId)
			{
				_explorerProcessId = explorerId;
				_failedScans = 0;
				_searchLogged = false;
			}
			shouldProbe = WindowScanGuard.HasExplorerProcessChanged(explorerId, _lastProbedExplorerId);
			if (shouldProbe)
			{
				_lastProbedExplorerId = explorerId;
			}
		}
		List<(nint, bool)> foundFlyouts = FindFlyouts();
		if ((foundFlyouts.Count == 0) & shouldProbe)
		{
			_probing = true;
			(float, bool)? capturedVolume = VolumeState.CaptureOutputVolume();
			try
			{
				KeybdEvent(VolumeUpKey, 0, 0u, 0u);
				KeybdEvent(VolumeUpKey, 0, KeyReleased, 0u);
				KeybdEvent(VolumeDownKey, 0, 0u, 0u);
				KeybdEvent(VolumeDownKey, 0, KeyReleased, 0u);
				Thread.Sleep(150);
			}
			finally
			{
				if (capturedVolume is { } originalVolume)
				{
					VolumeState.RestoreOutputVolume(originalVolume);
					Thread.Sleep(250);
					VolumeState.RestoreOutputVolume(originalVolume);
				}
				_probing = false;
			}
			foundFlyouts = FindFlyouts();
		}
		lock (_gate)
		{
			if (!_enabled)
			{
				return false;
			}
			_lastScanAt = Environment.TickCount64;
			HideAndTrackFlyouts(foundFlyouts);
			if (foundFlyouts.Count == 0)
			{
				_failedScans++;
				PlatformLog.Log($"Native volume flyout window not found on build {Environment.OSVersion.Version.Build}" + (shouldProbe ? "" : " (the volume is not nudged again for this Explorer)") + "; looking again when the volume next changes.");
				return false;
			}
			_failedScans = 0;
		}
		PlatformLog.Log("Native volume flyout hidden: " + DescribeFlyouts(foundFlyouts));
		return true;
	}

	public void KeepFlyoutsHidden()
	{
		bool lostWindow = false;
		lock (_gate)
		{
			if (!_enabled)
			{
				return;
			}
			foreach (var (hwnd, xaml) in _flyouts)
			{
				if (!IsWindow(hwnd))
				{
					lostWindow = true;
				}
				else if (NeedsParking(hwnd))
				{
					if (StillFlyout(hwnd, xaml)) ParkOffscreen(hwnd);
					else lostWindow = true;
				}
			}
			if ((_flyouts.Count > 0 && !lostWindow && _flyouts.Any(flyout => flyout.Xaml)) || !WindowScanGuard.CanRetryScan(_failedScans))
			{
				return;
			}
			long tickCount = Environment.TickCount64;
			if (tickCount - _lastScanAt < ScanIntervalSeconds * 1000)
			{
				return;
			}
			_lastScanAt = tickCount;
		}
		List<(nint, bool)> foundFlyouts = FindFlyouts();
		lock (_gate)
		{
			if (!_enabled)
			{
				return;
			}
			bool hasNewFlyout = foundFlyouts.Any(((nint Window, bool Xaml) candidate) => !_flyouts.Any(((nint Window, bool Xaml) existingFlyout) => existingFlyout.Window == candidate.Window));
			if ((foundFlyouts.Count > 0) | lostWindow)
			{
				HideAndTrackFlyouts(foundFlyouts);
			}
			if (foundFlyouts.Count == 0)
			{
				_failedScans++;
				if (!WindowScanGuard.CanRetryScan(_failedScans))
				{
					PlatformLog.Log($"Native volume flyout not found in {_failedScans} looks on build {Environment.OSVersion.Version.Build}; Glimbar stops looking until Explorer restarts, and Windows' own pop-up shows beside the island.");
				}
				else if (!_searchLogged)
				{
					PlatformLog.Log($"Native volume flyout still not found on build {Environment.OSVersion.Version.Build}; Windows' own pop-up may show beside the island.");
				}
				_searchLogged = true;
			}
			else if (hasNewFlyout)
			{
				PlatformLog.Log("Native volume flyout found and hidden: " + DescribeFlyouts(foundFlyouts));
				_searchLogged = false;
			}
			if (foundFlyouts.Count > 0)
			{
				_failedScans = 0;
			}
		}
	}

	public void DisableAndRestoreFlyouts()
	{
		lock (_gate)
		{
			_enabled = false;
			foreach (var (hwnd, isXaml) in _flyouts)
			{
				if (StillFlyout(hwnd, isXaml))
				{
					ShowWindowAsync(hwnd, RestoreWindow);
					if (isXaml)
					{
						ShowWindowAsync(hwnd, HideWindow);
					}
				}
			}
			_flyouts.Clear();
			_hasFlyout = false;
		}
	}

	private void HideAndTrackFlyouts(List<(nint Window, bool Xaml)> found)
	{
		found.RemoveAll(item => !StillFlyout(item.Window, item.Xaml));
		foreach (var (hwnd, _) in found)
		{
			if (NeedsParking(hwnd))
			{
				if (IsIconic(hwnd) && !_visibleParkingLogged && GetWindowRect(hwnd, out NativeRect bounds))
				{
					PlatformLog.Log($"Native volume flyout: found minimized but parked in sight at ({bounds.Left},{bounds.Top}) {bounds.Width}x{bounds.Height}; moved off the screens");
					_visibleParkingLogged = true;
				}
				ParkOffscreen(hwnd);
			}
		}
		_flyouts.Clear();
		_flyouts.AddRange(found);
		_hasFlyout = found.Count > 0;
	}

	private static bool NeedsParking(nint hwnd)
	{
		if (IsIconic(hwnd))
		{
			if (GetWindowRect(hwnd, out NativeRect bounds))
			{
				return WindowScanGuard.HasUsableWindowPosition(bounds.Left, bounds.Top);
			}
			return false;
		}
		return true;
	}

	private void ParkOffscreen(nint hwnd)
	{
		WindowPlacement placement = new WindowPlacement
		{
			Size = Marshal.SizeOf<WindowPlacement>()
		};
		if (GetWindowPlacement(hwnd, ref placement))
		{
			placement.Flags = SetMinPosition | AsyncWindowPlacement;
			placement.ShowCommand = ShowMinimizedNoActivate;
			placement.MinPosition = new PixelPoint
			{
				X = -32000,
				Y = -32000
			};
			if (SetWindowPlacement(hwnd, ref placement))
			{
				return;
			}
		}
		if (!_parkingFailureLogged)
		{
			PlatformLog.Log($"Native volume flyout: its window could not be parked off the screens (error {Marshal.GetLastPInvokeError()}); minimized where Windows puts it");
			_parkingFailureLogged = true;
		}
		ShowWindowAsync(hwnd, MinimizeWindow);
	}

	private static string DescribeFlyouts(List<(nint Window, bool Xaml)> found)
	{
		return string.Join(", ", found.Select(((nint Window, bool Xaml) flyout) => (!flyout.Xaml) ? "the classic box" : "the XAML pill above the taskbar"));
	}

	private static List<(nint Window, bool Xaml)> FindFlyouts()
	{
		List<(nint, bool)> flyouts = new List<(nint, bool)>();
		nint nativeHost = 0;
		while ((nativeHost = FindWindowExW(0, nativeHost, "NativeHWNDHost", "")) != 0)
		{
			if (FindWindowExW(nativeHost, 0, "DirectUIHWND", "") != 0)
			{
				flyouts.Add((nativeHost, false));
				break;
			}
		}
		nint xamlWindow = FindXamlFlyout();
		if (xamlWindow != 0)
		{
			flyouts.Add((xamlWindow, true));
		}
		return flyouts;
	}

	private static uint GetExplorerProcessId()
	{
		nint shellWindow = GetShellWindow();
		if (shellWindow == 0 || GetWindowThreadProcessId(shellWindow, out uint explorerId) == 0)
		{
			return 0u;
		}
		return explorerId;
	}

	private static nint FindXamlFlyout()
	{
		uint explorerId = GetExplorerProcessId();
		nint window = 0;
		while ((window = FindWindowExW(0, window, XamlHost, null)) != 0)
			if (IsXamlFlyout(window, explorerId)) return window;
		return 0;
	}

	private static bool StillFlyout(nint window, bool xaml)
	{
		var name = new char[64];
		int length = Win32NativeApi.GetClassName(window, name, name.Length);
		return name.AsSpan(0, length).SequenceEqual(xaml ? XamlHost : "NativeHWNDHost") &&
			(xaml ? IsXamlFlyout(window, GetExplorerProcessId()) : FindWindowExW(window, 0, "DirectUIHWND", "") != 0);
	}

	private static bool IsXamlFlyout(nint window, uint explorerId)
	{
		if (explorerId == 0 || GetWindowThreadProcessId(window, out uint ownerId) == 0 || ownerId != explorerId)
			return false;
		NativeRect bounds;
		if (IsIconic(window))
		{
			var placement = new WindowPlacement { Size = Marshal.SizeOf<WindowPlacement>() };
			if (!GetWindowPlacement(window, ref placement)) return false;
			bounds = placement.NormalBounds;
		}
		else if (!GetWindowRect(window, out bounds)) return false;
		return MatchesFlyout(GetWindowLongW(window, ExtendedStyle), ReadWindowBand(window), bounds);
	}

	// Explorer also hosts Task View in this class. A matching band never overrides the size guard.
	internal static bool MatchesFlyout(int style, uint? band, NativeRect bounds) =>
		(style & (Topmost | NoActivate)) == (Topmost | NoActivate) && band is null or FlyoutBand &&
		bounds.Width is > 0 and <= MaxFlyoutWidth && bounds.Height is > 0 and <= MaxFlyoutHeight;

	internal static uint? ReadWindowBand(nint hwnd)
	{
		if (_windowBandUnavailable)
		{
			return null;
		}
		try
		{
			return GetWindowBand(hwnd, out uint band) ? band : null;
		}
		catch (EntryPointNotFoundException)
		{
			_windowBandUnavailable = true;
			return null;
		}
	}

	public void Dispose()
	{
		DisableAndRestoreFlyouts();
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
	private static extern nint FindWindowExW(nint parentHwnd, nint childAfter, string? className, string? windowName);

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	private static extern bool ShowWindowAsync(nint hwnd, int command);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "IsIconic")]
	private static extern bool IsIconic(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
	private static extern int GetWindowLongW(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "GetShellWindow")]
	private static extern nint GetShellWindow();

	[DllImport("user32.dll", EntryPoint = "GetWindowRect")]
	private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "GetWindowBand")]
	private static extern bool GetWindowBand(nint hwnd, out uint band);

	[DllImport("user32.dll", EntryPoint = "keybd_event")]
	private static extern void KeybdEvent(byte virtualKey, byte scanCode, uint flags, nuint extraInfo);

	[DllImport("user32.dll", EntryPoint = "GetWindowPlacement", SetLastError = true)]
	private static extern bool GetWindowPlacement(nint hwnd, ref WindowPlacement placement);

	[DllImport("user32.dll", EntryPoint = "SetWindowPlacement", SetLastError = true)]
	private static extern bool SetWindowPlacement(nint hwnd, ref WindowPlacement placement);
}
