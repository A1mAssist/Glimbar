using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private IslandSide IslandSide => _settings.TaskbarPosition switch
	{
		"left" => IslandSide.Left,
		"right" => IslandSide.Right,
		_ => IslandSide.Bottom
	};

	private int GetSideReservedHeight(MonitorInfo monitor, IslandSide side)
	{
		if (side == IslandSide.Bottom)
		{
			return 0;
		}
		int reservedHeight = 0;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.Monitor.Bounds.Left == monitor.Bounds.Left && window.Monitor.Bounds.Top == monitor.Bounds.Top)
			{
				NativeRect compactBounds = window.GetCompactScreenBounds();
				int edgeClearance = (int)MathF.Round(54f * window.Scale) + 8;
				if ((side == IslandSide.Left) ? (compactBounds.Left < monitor.Bounds.Left + edgeClearance) : (compactBounds.Right > monitor.Bounds.Right - edgeClearance))
				{
					reservedHeight = Math.Max(reservedHeight, compactBounds.Bottom - monitor.Bounds.Top + 8);
				}
			}
		}
		return reservedHeight;
	}

	private bool UsesIslandTaskbarStyle()
	{
		return _settings.TaskbarStyle == "island";
	}

	private TaskbarOverlayList GetTaskbarOverlays() => new(_primaryTaskbarOverlay, _secondaryTaskbarOverlays);

	private readonly struct TaskbarOverlayList(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
	{
		public int Count => secondary.Count + (primary != null ? 1 : 0);
		public Enumerator GetEnumerator() => new(primary, secondary);
		public bool Contains(TaskbarOverlayController overlay) =>
			ReferenceEquals(overlay, primary) || secondary.Contains(overlay);
		public struct Enumerator
		{
			private readonly TaskbarOverlayController? _primary;
			private readonly List<TaskbarOverlayController> _secondary;
			private int _secondaryIndex;
			private bool _primaryPending;
			internal Enumerator(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
			{
				_primary = primary; _secondary = secondary; _secondaryIndex = -1; _primaryPending = primary != null;
			}
			public TaskbarOverlayController Current => _secondaryIndex < 0 ? _primary! : _secondary[_secondaryIndex];
			public bool MoveNext()
			{
				if (_primaryPending) { _primaryPending = false; return true; }
				return ++_secondaryIndex < _secondary.Count;
			}
		}
	}

	private bool HasTaskbarPointerInteraction()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.HasPointerInteraction()) return true;
		return false;
	}

	private bool HasTaskbarDraggingPin()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.IsDraggingPin()) return true;
		return false;
	}

	private bool ShouldUseCustomTaskbar()
	{
		if (_settings.CustomTaskbar)
		{
			return true;
		}
		return false;
	}

	private bool ShouldCaptureTaskbarGlass()
	{
		if ((ThemePalette.UsesGlassBlur(_settings.Surface) || _settings.Surface == "acrylic") && !_obsClient.ObsState.Active)
		{
			return !_cardRecorderActive;
		}
		return false;
	}
}
