using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed record TaskViewSource(nint Handle, uint Pid, string Title, Rect Frame, bool Minimized, bool Preview)
{
	internal bool Alive => Handle != 0 && Win32NativeApi.GetWindowThreadProcessId(Handle, out uint pid) != 0
		&& pid == Pid && Win32NativeApi.IsWindowVisible(Handle) && !WindowControlBounds.IsCloaked(Handle);

	internal static bool CanPreview(nint hwnd) => !MonitorWorkAreaQuery.IsMinimizedOffscreen(hwnd)
		&& (!Win32NativeApi.GetWindowDisplayAffinity(hwnd, out uint affinity) || affinity == 0);

	internal static List<TaskViewSource> Collect(OverviewDesktopService desktops)
	{
		var windows = new List<TaskViewSource>();
		var title = new char[512];
		Win32NativeApi.EnumWindows((hwnd, unused) =>
		{
			if (!Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint pid) == 0
				|| pid == (uint)Environment.ProcessId) return true;
			var facts = AltTabRingController.ReadWindowFacts(hwnd, title);
			if (!GameWindowPredicate.IsGameWindow(facts) || TaskbarDesktopMinimizer.IsDesktopShellWindow(hwnd)) return true;
			bool minimized = Win32NativeApi.IsIconic(hwnd);
			var frame = MonitorWorkAreaQuery.GetPeekBounds(hwnd, minimized, 0, 0);
			if (frame.Width < 2 || frame.Height < 2) return true;
			windows.Add(new(hwnd, pid, facts.Title, new Rect(frame.Left, frame.Top, frame.Width, frame.Height), minimized, CanPreview(hwnd)));
			return true;
		}, 0);
		// Don't make reentrant shell calls inside EnumWindows.
		windows.RemoveAll(w => !desktops.IsOnCurrentDesktop(w.Handle));
		return windows;
	}
}

internal sealed class TaskViewSession(WindowControlFactory controls, AppSettings settings, Action ended) : IDisposable
{
	private readonly OverviewDesktopService _desktops = new();
	private readonly List<TaskViewWindow> _screens = [];
	private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(260) };
	internal static bool ReduceMotion(AppSettings settings) =>
		SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
	private readonly bool _reduce = ReduceMotion(settings);
	private TaskViewWindow? _primary;
	private bool _disposed, _active, _rendering, _dragging;
	private double _progress, _start, _target, _duration;
	private long _timestamp;
	private TaskViewSource? _chosen;
	private nint _previous;
	internal bool WantsOpen { get; private set; }

	internal bool Present(bool preview)
	{
		_previous = Win32NativeApi.GetForegroundWindow();
		var monitors = Win32NativeApi.EnumerateMonitors();
		if (monitors.Count == 0) return false;
		controls.Theme.ApplyThemeSettings(settings);
		var desktops = _desktops.List();
		var sources = TaskViewSource.Collect(_desktops);
		Win32NativeApi.GetCursorPos(out var cursor);
		foreach (var monitor in monitors)
		{
			var bounds = monitor.Bounds;
			var screen = new TaskViewWindow(controls, this, _reduce);
			_screens.Add(screen);
			if (bounds.ContainsPoint(cursor.X, cursor.Y)) _primary = screen;
			screen.Deactivated += OnDeactivated;
			screen.Closed += OnClosed;
			if (!screen.Prepare(monitor, desktops, sources)) return false;
		}
		_primary ??= _screens[0];
		foreach (var screen in _screens) screen.Show();
		_watch.Tick += CheckWindows;
		_watch.Start();
		if (!preview) Settle(open: true);
		return true;
	}

	private void CheckWindows(object? sender, EventArgs args)
	{
		if (CaptureExclusionState.IsScreenshotActive()) { Dispose(); return; }
		if (_dragging || _progress < 1) return;
		foreach (var screen in _screens) screen.Prune();
	}

	private void OnDeactivated(object? sender, EventArgs args)
	{
		if (!_active || _disposed) return;
		Dispatcher.CurrentDispatcher.BeginInvoke(() =>
		{
			if (!_disposed && _active && !_screens.Any(w => w.IsActive)) Dispose();
		}, DispatcherPriority.Input);
	}

	private void OnClosed(object? sender, EventArgs args)
	{
		if (!_disposed && sender is TaskViewWindow window)
		{
			_screens.Remove(window);
			Dispose();
		}
	}

	internal void Step(int delta) => (_screens.FirstOrDefault(s => s.IsActive) ?? _primary)?.Step(delta);

	internal void Toggle() => Settle(!WantsOpen);

	internal void Choose(TaskViewSource? item)
	{
		if (_disposed) return;
		if (_dragging)
		{
			if (item == null) Dispose();
			return;
		}
		_chosen = item;
		Settle(open: false);
	}

	internal void Follow(TouchpadGesture gesture, bool closing)
	{
		if (_disposed) return;
		if (gesture.Phase == TouchpadPhase.Update)
		{
			if (!_dragging) _start = _progress;
			_dragging = true;
			_chosen = null;
			WantsOpen = !closing;
			_target = DragProgress(_start, closing, gesture.Progress);
			if (!_reduce) RequestFrame();
		}
		else Settle(gesture.Phase == TouchpadPhase.Commit ? !closing : closing);
	}

	internal static double DragProgress(double start, bool closing, double distance) =>
		start + ((closing ? 0 : 1) - start) * Math.Clamp(distance, 0, 1);

	internal void CancelDrag(bool closing)
	{
		if (_dragging) Settle(closing);
	}

	private void Settle(bool open)
	{
		if (_disposed) return;
		WantsOpen = open;
		_dragging = false;
		_start = _progress;
		_target = open ? 1 : 0;
		_timestamp = Stopwatch.GetTimestamp();
		_duration = (open ? 220 : 168) * Math.Sqrt(Math.Abs(_target - _start));
		if (open)
		{
			_chosen = null;
			if (!_active && _primary != null)
			{
				_primary.Activate();
				if (!_primary.IsActive) TaskbarActivator.ActivateWindow(new WindowInteropHelper(_primary).Handle);
				_active = true;
			}
		}
		if (_reduce || _duration < 1) Finish();
		else RequestFrame();
	}

	private void RequestFrame()
	{
		if (_rendering) return;
		_rendering = true;
		CompositionTarget.Rendering += Render;
	}

	private void StopFrames()
	{
		if (!_rendering) return;
		_rendering = false;
		CompositionTarget.Rendering -= Render;
	}

	private void Render(object? sender, EventArgs args)
	{
		if (_dragging)
		{
			StopFrames();
			Draw(_target);
			return;
		}
		double t = Stopwatch.GetElapsedTime(_timestamp).TotalMilliseconds / _duration;
		if (t >= 1) Finish();
		else Draw(_target + (_start - _target) * Math.Pow(1 - t, 3));
	}

	private void Draw(double progress)
	{
		_progress = progress;
		foreach (var window in _screens) window.Draw(progress, _chosen);
	}

	private void Finish()
	{
		StopFrames();
		if (_target == 1) { Draw(1); return; }
		bool restore = _active && _screens.Any(w => w.IsActive);
		var chosen = _chosen;
		Dispose();
		if (chosen is { Alive: true }) TaskbarActivator.ActivateWindow(chosen.Handle);
		else if (restore && _previous != 0 && Win32NativeApi.IsWindowVisible(_previous))
			Win32NativeApi.SetForegroundWindow(_previous);
	}

	internal void Native()
	{
		Dispose();
		KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, 9);
	}

	internal void ChangeDesktop(Func<OverviewDesktopService, bool> edit, bool dismiss = false, bool refreshWindows = false)
	{
		if (_disposed) return;
		if (!edit(_desktops))
		{
			foreach (var screen in _screens) screen.ShowError();
			return;
		}
		if (dismiss) { Dispose(); return; }
		var desktops = _desktops.List();
		var sources = refreshWindows ? TaskViewSource.Collect(_desktops) : null;
		foreach (var screen in _screens)
		{
			if (sources != null) screen.RefreshWindows(desktops, sources);
			else screen.SetDesktops(desktops);
		}
	}

	internal void Move(TaskViewSource source, Guid id)
	{
		if (_disposed || !source.Alive) return;
		if (_desktops.MoveWindow(source.Handle, id))
		{
			foreach (var screen in _screens) screen.Prune(source.Handle);
		}
		else foreach (var screen in _screens) screen.ShowError();
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		StopFrames();
		_watch.Stop();
		_watch.Tick -= CheckWindows;
		foreach (var window in _screens)
		{
			window.Closed -= OnClosed;
			window.Deactivated -= OnDeactivated;
			try { window.Close(); }
			catch (InvalidOperationException ex) { AppLogger.Log("Task view: closing a display: " + ex.Message); }
		}
		_screens.Clear();
		_desktops.Dispose();
		ended();
	}
}
