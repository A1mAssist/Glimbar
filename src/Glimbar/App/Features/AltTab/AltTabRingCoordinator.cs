using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Features.Display;
using Glimbar.App.Runtime;
using Glimbar.Core.Security;
using Glimbar.Core.Input;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.AltTab;

internal sealed class AltTabRingCoordinator : IDisposable
{
	private const double RecentRingUseSeconds = 120.0;
	private const int AltKey = 18;

	private sealed record RingLook(IslandWindow[] Hosts, AppRuleSet Rules, bool Game, nint Front);

	private AltTabRingHook? _hook;
	private AltTabRingController? _controller;
	private readonly ConcurrentQueue<RingKey> _ringKeys = new();
	private readonly SwipeBuffer _swipes = new();
	private bool _ringAllowed;
	private volatile RingLook? _look;
	private nint _lastForegroundWindow;
	private double _lastForegroundAt;
	private double _lastRingUseAt = double.NegativeInfinity;
	private long _nextDiagnosticAt;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Func<bool> _taskViewShowing;
	internal bool TaskViewShowing => _taskViewShowing();
	private readonly IReadOnlyList<IslandWindow> _windows;
	private DisplayCoordinator _display = null!;
	private bool _disposed;
	private bool _swiping;

	internal AltTabRingCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> windows, Func<bool> taskViewShowing)
	{
		_taskViewShowing = taskViewShowing;
		_settingsStore = settingsStore;
		_windows = windows;
	}

	internal void AttachDisplay(DisplayCoordinator display) => _display = display;

	// The key queue can be empty while a held Alt+Tab is still waiting to appear.
	internal bool HasWork => IsSelecting || IsVisible || !_ringKeys.IsEmpty || _swipes.Pending || _swiping;
	internal double RevealAt => _controller?.RevealAt ?? double.PositiveInfinity;
	internal bool NeedsAnimationFrame => _controller?.NeedsAnimationFrame() ?? false;
	internal bool IsVisible => _controller?.IsVisible() ?? false;
	internal bool IsSelecting => _controller?.IsSelecting() == true;
	internal string FrameTimings => _controller?.DescribeFrameTimings() ?? "no frame";

	// The render loop only needs the latest position, but must see the final position before each lift.
	internal sealed class SwipeBuffer
	{
		private readonly System.Threading.Lock _gate = new();
		private readonly List<TouchpadGesture> _events = [];
		private int _generation;
		private volatile bool _pending;
		internal bool Pending => _pending;

		internal void Clear(int? generation = null)
		{
			lock (_gate)
			{
				if (generation.HasValue) _generation = generation.Value;
				_events.Clear();
				_pending = false;
			}
		}

		internal bool Enqueue(TouchpadGesture gesture, int generation)
		{
			lock (_gate)
			{
				if (generation != _generation) return false;
				bool wake = !_pending;
				if (_pending && _events[^1].IsSupersededBy(gesture))
					_events[^1] = gesture;
				else _events.Add(gesture);
				_pending = true;
				return wake;
			}
		}

		internal bool TryTake(out TouchpadGesture gesture)
		{
			lock (_gate)
			{
				if (!_pending) { gesture = default; return false; }
				gesture = _events[0];
				_events.RemoveAt(0);
				_pending = _events.Count != 0;
				return true;
			}
		}
	}

	internal void QueueSwipe(TouchpadGesture gesture, int generation)
	{
		// Wake the loop without invalidating every island or scheduling a maintenance pass.
		if (_swipes.Enqueue(gesture, generation)) _display.RedrawPrimaryIsland();
	}

	private void Swipe(TouchpadGesture gesture, double nowSeconds)
	{
		if (_disposed || (!_swiping && (gesture.Phase == TouchpadPhase.Cancel || IsSelecting)))
			return;
		if (!_swiping)
		{
			if (TaskSwitcherDetector.IsTaskSwitcherOpen()) return;
			var controller = GetOrCreateController();
			controller.SwitcherStyle = SwitcherLayout.NormalizeStyle(_settingsStore.Current.AltTabStyle);
			controller.BeginSelection(nowSeconds, gesture.Direction == TouchpadDirection.Right);
			_swiping = controller.IsSelecting();
			if (!_swiping) return;
		}
		if (gesture.Phase != TouchpadPhase.Update)
		{
			_swiping = false;
			HandleKey(gesture.Phase == TouchpadPhase.Commit ? RingKey.Commit : RingKey.Cancel, nowSeconds);
		}
		else _controller!.FollowSwipe(gesture.Distance);
	}

	internal void CancelSwipe(int? generation = null)
	{
		_swipes.Clear(generation);
		if (!_swiping) return;
		_swiping = false;
		_controller?.CancelSelection();
	}

	internal void Tick(double nowSeconds, float deltaSeconds, nint foregroundWindow)
	{
		if (_swiping || _swipes.Pending)
		{
			if (TaskViewShowing || CaptureExclusionState.IsScreenshotActive()) CancelSwipe();
			else if (_swipes.Pending)
			{
				while (_swipes.TryTake(out var gesture)) Swipe(gesture, nowSeconds);
			}
		}
		bool enabled = _settingsStore.Current.AltTabAnimation;
		bool suppressed = _display.HasVisibleFullscreenIsland() || _display.HasForegroundFullscreenContent();
		_ringAllowed = enabled && !suppressed;
		RefreshLook(enabled, suppressed);
		if (enabled && _hook == null)
		{
			_hook = new AltTabRingHook(ShouldShow, item =>
			{
				_ringKeys.Enqueue(item);
				_display.InvalidateIsland();
			});
		}
		if (!enabled && _hook != null)
		{
			_hook.Dispose();
			_hook = null;
			if (!_swiping) _controller?.CancelSelection();
		}
		while (_ringKeys.TryDequeue(out RingKey result))
		{
			if (result is RingKey.Open or RingKey.OpenBack) CancelSwipe();
			_lastRingUseAt = nowSeconds;
			HandleKey(result, nowSeconds);
		}
		if (enabled && _ringAllowed)
		{
			bool altHeld = (Win32NativeApi.GetAsyncKeyState(AltKey) & 0x8000) != 0;
			bool recentlyUsed = nowSeconds - _lastRingUseAt <= RecentRingUseSeconds;
			if ((altHeld || recentlyUsed) && (foregroundWindow != _lastForegroundWindow || nowSeconds - _lastForegroundAt >= 15.0))
			{
				_lastForegroundWindow = foregroundWindow;
				_lastForegroundAt = nowSeconds;
				GetOrCreateController().ScheduleForegroundCapture(foregroundWindow);
			}
		}
		_controller?.AdvanceFrame(deltaSeconds, nowSeconds, foregroundWindow);
	}

	internal void CheckForAdapterChange() => _controller?.CheckForAdapterChange();

	internal bool TryRenderFrame()
	{
		try
		{
			return _controller?.TryRenderFrame() ?? false;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Alt+Tab ring: " + exception.Message);
			return false;
		}
	}

	private void RefreshLook(bool enabled, bool suppressed)
	{
		if (!enabled)
		{
			_look = null;
			return;
		}
		IReadOnlyList<IslandWindow> windows = _windows;
		nint foreground = windows.Count == 0 ? 0 : windows[0].ForegroundWatcher.ForegroundHwnd;
		AppRuleSet rules = _display.AppRuleSet;
		RingLook? previous = _look;
		if (previous == null || previous.Game != suppressed || previous.Front != foreground || previous.Rules != rules ||
			!SameHosts(previous.Hosts, windows))
		{
			_look = new RingLook(windows.ToArray(), rules, suppressed, foreground);
		}
	}

	private static bool SameHosts(IslandWindow[] hosts, IReadOnlyList<IslandWindow> windows)
	{
		if (hosts.Length != windows.Count)
			return false;
		for (int index = 0; index < hosts.Length; index++)
			if (!ReferenceEquals(hosts[index], windows[index]))
				return false;
		return true;
	}

	private bool ShouldShow()
	{
		RingLook? look = _look;
		if (look is null) return false;
		if (TaskViewShowing) return PassThrough("Glimbar Task View is open");
		if (TaskSwitcherDetector.IsTaskSwitcherOpen())
			return PassThrough("Windows' switcher is open");
		nint foreground = Win32NativeApi.GetForegroundWindow();
		if (look.Game || look.Front != foreground || !look.Hosts.All(window => window.ForegroundWatcher.HasSettled()))
		{
			foreach (IslandWindow window in look.Hosts)
				window.ForegroundWatcher.RefreshOcclusion(true);
		}
		if (look.Rules.GetRuleCount() == 0 && Array.TrueForAll(look.Hosts, static window =>
			!window.ForegroundWatcher.ForegroundIsGame && window.ForegroundWatcher.CurrentOcclusion != Occlusion.Fullscreen))
			return true;

		bool allowed = ScreenVisibilityRule.NeedsHideOnOtherScreens(false, look.Hosts.Select(window =>
		{
			ForegroundWindowWatcher watcher = window.ForegroundWatcher;
			// Island placement may fall back to the app behind the foreground window. Keyboard rules must not.
			var rule = look.Rules.GetRuleCount() == 0 ? null : look.Rules.Lookup(
				ProcessRuleMatcher.ForegroundTarget(watcher, Win32NativeApi.GetMonitorDeviceName(window.Monitor)));
			bool game = !watcher.IsForegroundDesktopOrOnAnotherMonitor() && ProcessRuleMatcher.ShouldHide(rule, watcher);
			return new AltTabScreen(game || watcher.CurrentOcclusion == Occlusion.Fullscreen,
				window.IsHidden, game || watcher.IsForegroundGameOrWindowOwner());
		}));
		if (allowed) return true;
		return PassThrough("a game or fullscreen window is active", look.Hosts);
	}

	private AltTabRingController GetOrCreateController()
	{
		if (_controller != null)
			return _controller;
		_controller = new AltTabRingController();
		_controller.SelectionCompleted += windowHandle =>
		{
			_swiping = false;
			_hook?.ResetRingState();
			if (windowHandle != 0)
				TaskbarActivator.ActivateWindow(windowHandle);
		};
		return _controller;
	}

	private void HandleKey(RingKey key, double nowSeconds)
	{
		AltTabRingController controller = GetOrCreateController();
		switch (key)
		{
			case RingKey.Open:
			case RingKey.OpenBack:
				controller.SwitcherStyle = SwitcherLayout.NormalizeStyle(_settingsStore.Current.AltTabStyle);
				controller.BeginSelection(nowSeconds, key == RingKey.OpenBack);
				if (!controller.IsSelecting())
					_hook?.ResetRingState();
				break;
			case RingKey.Next:
				controller.MoveSelection(1);
				break;
			case RingKey.Previous:
				controller.MoveSelection(-1);
				break;
			case RingKey.Cancel:
				controller.CancelSelection();
				break;
			case RingKey.CloseChosen:
				controller.CloseSelectedWindow();
				break;
			case RingKey.Commit:
				{
					nint windowHandle = controller.CommitSelection();
					if (windowHandle != 0)
						TaskbarActivator.ActivateWindow(windowHandle);
					break;
				}
		}
	}

	private bool PassThrough(string reason, IslandWindow[]? hosts = null)
	{
		long now = Environment.TickCount64;
		if (now >= _nextDiagnosticAt)
		{
			_nextDiagnosticAt = now + 60_000;
			var watcher = hosts?.FirstOrDefault(window => !window.ForegroundWatcher.IsForegroundDesktopOrOnAnotherMonitor())?.ForegroundWatcher;
			if (watcher != null)
				reason += $"; active {watcher.ForegroundProcessName}, game={watcher.ForegroundIsGame}, over the island {watcher.TopWindowProcessName}, exclusive={watcher.ExclusiveFullscreen}";
			AppLogger.Log($"Alt+Tab ring: Windows' own Alt+Tab ({reason})");
		}
		return false;
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_swipes.Clear();
		_hook?.Dispose();
		_hook = null;
		_controller?.Dispose();
		_controller = null;
		_look = null;
		while (_ringKeys.TryDequeue(out _))
		{
		}
	}
}
