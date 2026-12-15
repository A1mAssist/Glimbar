using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using Glimbar.Core.Taskbar;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal static class BarPlacementCalculator
{
	internal sealed record BarPlaces
	{
		public NativeRect Screen { get; set; }

		public IReadOnlyDictionary<nint, SKRectI> Places { get; set; }

		public BarPlaces(NativeRect screen, IReadOnlyDictionary<nint, SKRectI> places)
		{
			this.Screen = screen;
			this.Places = places;
		}

		public void Deconstruct(out NativeRect screen, out IReadOnlyDictionary<nint, SKRectI> places)
		{
			screen = Screen;
			places = Places;
		}
	}

	private static volatile IReadOnlyList<BarPlaces> _barPlaces = Array.Empty<BarPlaces>();

	private static readonly HashSet<ApplicationWindow> _knownWindows = new HashSet<ApplicationWindow>();

	private static int _placementLogCount;

	public static void SetMinimizeTargets(IReadOnlyList<BarPlaces> places)
	{
		_barPlaces = places;
	}

	// Shell callbacks can still be reading the previous snapshot on another thread.
	// Recompute the live geometry in private storage and publish only changed maps.
	internal sealed class SnapshotBuilder
	{
		private readonly List<BarPlaces> _pending = [];
		private Dictionary<nint, SKRectI> _scratch = new();
		private BarPlaces[] _last = [];

		internal void Begin() => _pending.Clear();

		internal void Add(TaskbarOverlayController controller, TaskbarScene scene)
		{
			_scratch.Clear();
			Collect(controller, scene, _scratch);
			var screen = controller.MonitorBounds;
			if (_pending.Count < _last.Length && Matches(_last[_pending.Count], screen))
			{
				_pending.Add(_last[_pending.Count]);
				return;
			}
			_pending.Add(new BarPlaces(screen, _scratch));
			_scratch = new();
		}

		private bool Matches(BarPlaces last, NativeRect screen)
		{
			if (!RectEquals(last.Screen, screen) || last.Places.Count != _scratch.Count) return false;
			foreach (var (handle, bounds) in _scratch)
				if (!last.Places.TryGetValue(handle, out var previous) || previous != bounds) return false;
			return true;
		}

		internal IReadOnlyList<BarPlaces> Build()
		{
			if (_last.Length == _pending.Count)
			{
				int i = 0;
				while (i < _last.Length && ReferenceEquals(_last[i], _pending[i])) i++;
				if (i == _last.Length) return _last;
			}
			return _last = _pending.ToArray();
		}
	}

	private static void Collect(TaskbarOverlayController controller, TaskbarScene scene, Dictionary<nint, SKRectI> placements)
	{
		SKRectI? overflowBounds = null;
		for (int index = 0; index < controller.GetSlotCount(); index++)
		{
			TaskbarSlot slot = controller.GetSlot(index);
			if (slot.Kind == TaskbarSlotKind.AppsMore)
			{
				overflowBounds = controller.GetSlotBounds(index);
			}
			if (slot.Kind != TaskbarSlotKind.App || slot.Index < 0 || slot.Index >= scene.Apps.Count)
			{
				continue;
			}
			SKRectI slotBounds = controller.GetSlotBounds(index);
			if (slotBounds.Width <= 0 || slotBounds.Height <= 0)
			{
				continue;
			}
			var windows = scene.Apps[slot.Index].Windows;
			for (int i = 0; i < windows.Count; i++) placements[windows[i].Handle] = slotBounds;
		}
		if (overflowBounds is { Width: > 0, Height: > 0 } overflowSlot)
		{
			for (int i = 0; i < scene.Apps.Count; i++)
			{
				var windows = scene.Apps[i].Windows;
				for (int j = 0; j < windows.Count; j++) placements.TryAdd(windows[j].Handle, overflowSlot);
			}
		}
	}

	public static void UpdateWindowSet(IEnumerable<ApplicationWindow> windows)
	{
		HashSet<ApplicationWindow> currentWindows = windows.ToHashSet();
		ApplicationWindow[] removedWindows = _knownWindows.Where((ApplicationWindow window) => !currentWindows.Contains(window)).ToArray();
		foreach (ApplicationWindow removedWindow in removedWindows)
		{
			_knownWindows.Remove(removedWindow);
		}
		foreach (ApplicationWindow window in currentWindows)
		{
			if (_knownWindows.Add(window))
			{
				nint windowHandle = window.Handle;
				window.GetButtonRect += delegate (ref NativeMethods.ShortRect reference)
				{
					ApplyMinimizePlacement(windowHandle, ref reference);
				};
			}
		}
	}

	private static void ApplyMinimizePlacement(nint hwnd, ref NativeMethods.ShortRect targetRect)
	{
		if (FindPlaceForWindow(hwnd) is { } bounds)
		{
			targetRect = new NativeMethods.ShortRect(ToShort(bounds.Left), ToShort(bounds.Top), ToShort(bounds.Right), ToShort(bounds.Bottom));
			if (_placementLogCount < 3)
			{
				_placementLogCount++;
				AppLogger.Log($"Taskbar: a window minimizes to its place on the bar ({bounds})");
			}
		}
	}

	internal static SKRectI? FindPlaceForWindow(nint hwnd)
	{
		IReadOnlyList<BarPlaces> barPlaces = _barPlaces;
		if (barPlaces.Count == 0)
		{
			return null;
		}
		NativeRect? windowScreen = GetMonitorWorkArea(hwnd);
		SKRectI? fallback = null;
		foreach (BarPlaces bar in barPlaces)
		{
			if (!bar.Places.TryGetValue(hwnd, out var placement))
			{
				continue;
			}
			if (windowScreen is { } screen && RectEquals(screen, bar.Screen))
			{
				return placement;
			}
			fallback ??= placement;
		}
		return fallback;
	}

	private static NativeRect? GetMonitorWorkArea(nint hwnd)
	{
		nint monitorHandle = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		if (monitorHandle == 0)
		{
			return null;
		}
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(monitorHandle, ref monitorInfo))
		{
			return null;
		}
		return monitorInfo.Bounds;
	}

	private static bool RectEquals(NativeRect left, NativeRect right)
	{
		if (left.Left == right.Left && left.Top == right.Top && left.Right == right.Right)
		{
			return left.Bottom == right.Bottom;
		}
		return false;
	}

	private static short ToShort(int value)
	{
		return (short)Math.Clamp(value, -32768, 32767);
	}
}
