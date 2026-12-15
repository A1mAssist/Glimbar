using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Core.Security;
using SharpGen.Runtime;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TickAltTabRing(double nowSeconds, float deltaSeconds)
	{
		bool enabled = _settings.AltTabAnimation;
		bool suppressed = HasVisibleFullscreenIsland() || HasForegroundFullscreenContent();
		_ringAllowed = enabled && !suppressed;
		RefreshRingLook(enabled, suppressed);
		if (enabled && _ringHook == null)
		{
			_ringHook = new AltTabRingHook(ShouldShowAltTabRing, (RingKey item) =>
			{
				_ringKeys.Enqueue(item);
				InvalidateIsland();
			});
		}
		if (!enabled && _ringHook != null)
		{
			_ringHook.Dispose();
			_ringHook = null;
			_ringController?.CancelSelection();
		}
		while (_ringKeys.TryDequeue(out var result))
		{
			HandleRingKey(result, nowSeconds);
		}
		if (enabled && _ringAllowed)
		{
			nint windowHandle = Win32NativeApi.GetForegroundWindow();
			if (windowHandle != _lastRingForegroundWindow || nowSeconds - _lastRingForegroundAt >= 15.0)
			{
				_lastRingForegroundWindow = windowHandle;
				_lastRingForegroundAt = nowSeconds;
				GetOrCreateAltTabRingController().ScheduleForegroundCapture(windowHandle);
			}
		}
		_ringController?.AdvanceFrame(deltaSeconds, nowSeconds);
	}

	private void RefreshRingLook(bool enabled, bool suppressed)
	{
		if (!enabled)
		{
			_look = null;
			return;
		}
		nint foreground = _islandWindows.Count == 0 ? 0 : IslandWindow.ForegroundWatcher.ForegroundHwnd;
		var rules = ProcessRuleSet;
		var previous = _look;
		if (previous == null || previous.Game != suppressed || previous.Front != foreground || previous.Rules != rules ||
			!previous.Hosts.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(_islandWindows), EqualityComparer<IslandWindow>.Default))
		{
			_look = new RingLook(_islandWindows.ToArray(), rules, suppressed, foreground);
		}
	}

	private bool ShouldShowAltTabRing()
	{
		RingLook? look = _look;
		if (look is null)
		{
			return false;
		}
		if (TaskSwitcherDetector.IsTaskSwitcherOpen())
		{
			return false;
		}
		if (!look.Game && look.Front == Win32NativeApi.GetForegroundWindow() && look.Hosts.All((IslandWindow islandWindow) => islandWindow.ForegroundWatcher.HasSettled()))
		{
			return true;
		}
		foreach (var window in look.Hosts)
			window.ForegroundWatcher.RefreshOcclusion(true);

		return ScreenVisibilityRule.NeedsHideOnOtherScreens(false, look.Hosts.Select(window =>
		{
			var watcher = window.ForegroundWatcher;
			bool hide = watcher.CurrentOcclusion == Occlusion.Fullscreen || ShouldHideForRule(ResolveProcessRule(look.Rules, watcher), watcher);
			return new AltTabScreen(hide, window.IsHidden, watcher.IsForegroundGameOrWindowOwner());
		}));
	}

	private AltTabRingController GetOrCreateAltTabRingController()
	{
		if (_ringController != null)
		{
			return _ringController;
		}
		_ringController = new AltTabRingController();
		_ringController.SelectionCompleted += (nint windowHandle) =>
		{
			_ringHook?.ResetRingState();
			if (windowHandle != 0)
			{
				TaskbarActivator.ActivateWindow(windowHandle);
			}
		};
		return _ringController;
	}

	private void HandleRingKey(RingKey key, double nowSeconds)
	{
		AltTabRingController controller = GetOrCreateAltTabRingController();
		switch (key)
		{
			case RingKey.Open:
			case RingKey.OpenBack:
				controller.SwitcherStyle = SwitcherLayout.NormalizeStyle(_settings.AltTabStyle);
				controller.BeginSelection(nowSeconds, key == RingKey.OpenBack);
				if (!controller.IsSelecting())
				{
					_ringHook?.ResetRingState();
				}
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
			case RingKey.Passed:
				LogAltTabRingDiagnostics(nowSeconds);
				break;
			case RingKey.Commit:
				{
					nint windowHandle = controller.CommitSelection();
					if (windowHandle != 0)
					{
						TaskbarActivator.ActivateWindow(windowHandle);
					}
					break;
				}
		}
	}

	private void LogAltTabRingDiagnostics(double nowSeconds)
	{
		if (!(nowSeconds - _lastRingDiagnosticAt < 60.0))
		{
			_lastRingDiagnosticAt = nowSeconds;
			IslandWindow? window = _islandWindows.FirstOrDefault((IslandWindow candidate) => candidate.IsFullscreenOrGame);
			if (window == null)
			{
				AppLogger.Log("Alt+Tab ring: Windows' own Alt+Tab (its switcher was still on the screen, or a game has only just gone)");
				return;
			}
			ForegroundWindowWatcher watcher = window.ForegroundWatcher;
			string value = ((window.CurrentOcclusion == Occlusion.Fullscreen) ? "a fullscreen window" : "a game");
			AppLogger.Log($"Alt+Tab ring: Windows' own Alt+Tab, {value} in front (active {watcher.ForegroundProcessName}{(watcher.ForegroundIsGame ? ", taken for a game" : "")}, over the island {((watcher.TopWindowProcessName.Length > 0) ? watcher.TopWindowProcessName : "nothing")}{(watcher.ExclusiveFullscreen ? ", Windows says fullscreen" : "")})");
		}
	}

	private bool NeedsAltTabRingFrame()
	{
		return _ringController?.NeedsAnimationFrame() ?? false;
	}

	private bool IsAltTabRingOpen()
	{
		return _ringController?.IsVisible() ?? false;
	}

	private bool TryRenderAltTabRingFrame()
	{
		try
		{
			return _ringController?.TryRenderFrame() ?? false;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Alt+Tab ring: " + exception.Message);
			return false;
		}
	}
}
