using System;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;
using static Glimbar.Shell.Taskbar.ShellWin32Interop;

namespace Glimbar.Shell.Taskbar;

// The source is read-only. Even on process termination Windows only has to discard our popup.
internal sealed class TaskbarWindowPeek : IDisposable
{
	private const uint Popup = 0x80000000;
	private const uint Topmost = 0x8;
	private const uint Cloaked = 14;
	private const uint NoOwnerZOrder = 0x200;
	private const int GeometryIntervalMs = 80;
	private const int RetryIntervalMs = 500;
	private readonly DwmThumbnailSession _thumbnail = new();
	private nint _window;
	private nint _behind;
	private uint _processId;
	private SKRectI _bounds;
	private SKImage? _snapshot;
	private long _nextCheck;
	private bool _minimized;

	internal nint Target { get; private set; }

	internal void Update(nint source, nint behind, TaskbarThumbnailCache? pictures)
	{
		if (source == 0 || behind == 0 || source == behind)
		{
			Hide();
			return;
		}

		bool changed = Target != source || _behind != behind;
		if (changed)
		{
			if (_snapshot != null || (_behind != 0 && _behind != behind))
				ReleaseSurface();
			_processId = 0;
			Target = source;
			_behind = behind;
		}
		if (Win32NativeApi.GetWindowThreadProcessId(source, out uint pid) == 0 || pid == (uint)Environment.ProcessId
			|| (_processId != 0 && pid != _processId) || !Win32NativeApi.IsWindowVisible(source)
			|| !Win32NativeApi.IsWindowVisible(behind))
		{
			ReleaseSurface();
			return;
		}
		_processId = pid;
		long now = Environment.TickCount64;
		bool minimized = Win32NativeApi.IsIconic(source);
		bool stateChanged = changed || minimized != _minimized;
		if (!stateChanged && now < _nextCheck)
			return;
		_minimized = minimized;
		_nextCheck = now + GeometryIntervalMs;
		if (!CanShowPicture(source))
		{
			ReleaseSurface();
			return;
		}

		// A minimized, non-redirected surface may register successfully but display only black.
		bool snapshotOnly = minimized && MonitorWorkAreaQuery.IsMinimizedOffscreen(source);
		// Once a snapshot is up, keep it stable until the window changes state or the pointer re-enters.
		if (!snapshotOnly && (_snapshot == null || stateChanged))
		{
			if (TryShowLive())
				return;
			_nextCheck = now + RetryIntervalMs;
		}
		if (pictures?.GetImage(source, forPeek: true) is not { } picture || !TryShowSnapshot(picture))
			ReleaseSurface();
	}

	internal static bool CanShowPicture(nint source) =>
		!(Win32NativeApi.DwmGetWindowAttribute(source, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
		&& !(Win32NativeApi.GetWindowDisplayAffinity(source, out uint affinity) && affinity != 0);

	private bool TryShowLive()
	{
		if (_snapshot != null)
			ReleaseSurface();
		if (!EnsureWindow(live: true) || !_thumbnail.TryGetSourceSize(_window, Target, out int width, out int height))
			return false;
		var bounds = MonitorWorkAreaQuery.GetPeekBounds(Target, _minimized, width, height);
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return false;
		var destination = new NativeRect { Right = bounds.Width, Bottom = bounds.Height };
		bool firstFrame = _bounds.IsEmpty || _bounds != bounds;
		if (!_thumbnail.TryUpdateThumbnail(_window, Target, destination, byte.MaxValue, _minimized, cropToFrame: false)
			|| !Place(bounds))
			return false;
		if (firstFrame && TaskbarActivator.LoopDebugEnabled)
			AppLogger.Log($"Taskbar peek: DWM for 0x{Target:X}, {width}x{height} -> {bounds.Width}x{bounds.Height}, minimized={_minimized}");
		return true;
	}

	private bool TryShowSnapshot(SKImage picture)
	{
		var frame = MonitorWorkAreaQuery.GetPeekBounds(Target, _minimized, 0, 0);
		var bounds = MonitorWorkAreaQuery.FitSource(frame, picture.Width, picture.Height,
			restored: _minimized, allowUpscale: false);
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return false;
		if (_snapshot == null)
			ReleaseSurface();
		if (!EnsureWindow(live: false))
			return false;
		if (_snapshot != picture || _bounds.Size != bounds.Size)
		{
			using var surface = new LayeredWidgetSurface();
			if (!surface.UpdateImage(_window, picture, bounds.Width, bounds.Height))
				return false;
			_snapshot = picture;
			if (TaskbarActivator.LoopDebugEnabled)
				AppLogger.Log($"Taskbar peek: snapshot for 0x{Target:X}, {picture.Width}x{picture.Height} -> {bounds.Width}x{bounds.Height}, minimized={_minimized}");
		}
		return Place(bounds);
	}

	private bool EnsureWindow(bool live)
	{
		if (_window != 0)
		{
			if (OwnsWindow())
				return true;
			_window = 0;
			ReleaseSurface();
		}
		// Use an empty, hidden top-level window. No swap chain or CPU copies for live content.
		const uint styles = WsExLayered | WsExToolWindow | WsExTransparent | WsExNoActivate | Topmost;
		_window = Win32NativeApi.CreateWindowEx(styles | (live ? WsExNoRedirectionBitmap : 0), "Static", "",
			Popup, 0, 0, 1, 1, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);
		if (_window == 0)
			return false;
		ReapplyCaptureExclusion();
		return !live || Win32NativeApi.SetLayeredWindowAttributes(_window, 0, byte.MaxValue, LwaAlpha);
	}

	private bool Place(SKRectI bounds)
	{
		if (_bounds == bounds)
			return true;
		if (!Win32NativeApi.SetWindowPos(_window, _behind, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
			SwpShowWindow | SwpNoActivate | NoOwnerZOrder))
			return false;
		_bounds = bounds;
		return true;
	}

	private bool OwnsWindow() => _window != 0 && Win32NativeApi.GetWindowThreadProcessId(_window, out uint owner) != 0
		&& owner == (uint)Environment.ProcessId;

	internal void ReapplyCaptureExclusion()
	{
		if (OwnsWindow())
			CaptureExclusionState.ApplyWindowDisplayAffinity(_window);
	}

	private void ReleaseSurface()
	{
		_thumbnail.ReleaseThumbnail();
		if (OwnsWindow())
			Win32NativeApi.DestroyWindow(_window);
		_window = 0;
		_bounds = default;
		_snapshot = null;
	}

	internal void Hide(bool releaseWindow = false)
	{
		if (Target == 0 && !releaseWindow)
			return;
		// Reuse the empty live host across adjacent cards; never retain a source or a layered bitmap.
		if (!releaseWindow && _snapshot == null && OwnsWindow())
		{
			Win32NativeApi.ShowWindow(_window, 0);
			_thumbnail.ReleaseThumbnail();
			_bounds = default;
		}
		else
			ReleaseSurface();
		Target = _behind = 0;
		_processId = 0;
	}

	public void Dispose() => Hide(releaseWindow: true);
}
