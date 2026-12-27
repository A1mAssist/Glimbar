using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal sealed partial class AppLauncherPanel
{
		public sealed class AppLaunchTiming
		{
			public int ShowId;

			public required AppLauncherPanel Launcher;

			public long ReadyAt;

			public PixelRect TargetBounds;

			public bool IsFirstShow;

			public OpenTiming RequestTiming;

			public long OpenedAt;

			public long? BackdropReadyAt;

			internal void OnBackdropReady()
			{
				BackdropReadyAt = Environment.TickCount64;
				WaitForFrames();
			}

			internal void WaitForFrames()
			{
				if (ShowId != Launcher._showId)
					return;

				ReadyAt = Environment.TickCount64;
				Launcher.TraceStep("ready");
				// First presentation needs a full snapshot. On reuse the window is
				// already sized and its content stays transparent until RevealLauncherContent.
				Launcher.RunAfterFrames(PresentWindow, IsFirstShow || !Launcher._usesBackdrop ? 2 : 1);
			}

			private void PresentWindow()
			{
				var panel = Launcher;
				if (ShowId != panel._showId)
					return;

				PixelRect target = TargetBounds;
				PixelRect start = panel._usesBackdrop ? panel.OffsetRectForAnchor(target) : target;
				panel.TraceStep("frames drawn");
				if (IsFirstShow)
					panel.ResizeAndCenterWindow(panel._window, start, () => panel.MoveWindowToRect(start));
				else
					panel.MoveWindowToRect(start);

				panel._hasShown = true;
				panel.TraceStep("moved in");
				panel._contentReady = true;
				if (panel._usesBackdrop)
					panel.AnimateWindowPosition(start, target, OpenDurationMs, true, OnSlideCompleted);
				else
					WindowBackdrop.ClearRegion(panel._window);

				panel._window.Activate();
				panel.TraceStep("activated");
				panel._searchBox.Focus();
				Keyboard.Focus(panel._searchBox);
				panel.TraceStep("focused");
				panel.RevealLauncherContent();
				panel.TraceStep("revealed");
				panel._stallWatchdog?.Dispose();
				panel._previousMouseButtons = panel.ReadMouseButtonMask();
				panel._outsideClickTimer.Start();
				ReportOpenTiming(Environment.TickCount64);
				if (!panel._usesBackdrop)
					panel.OnOpenSettled();
			}

			private void OnSlideCompleted()
			{
				WindowBackdrop.ClearRegion(Launcher._window);
				Launcher.OnOpenSettled();
			}

			private void ReportOpenTiming(long shownAt)
			{
				var timing = RequestTiming;
				long openedAt = OpenedAt;
				long readyAt = ReadyAt;
				long elapsed = shownAt - timing.Asked;
				if (elapsed > 400 || TaskbarActivator.LoopDebugEnabled)
				{
					string glass = BackdropReadyAt is long glassReadyAt ? $" with its glass in {glassReadyAt - openedAt} ms" : "";
					AppLogger.Log($"Start: in {elapsed} ms after it was asked for (to the loop {timing.Loop - timing.Asked} ms, " +
						$"waiting for the window thread {openedAt - timing.Loop} ms, ready in {readyAt - openedAt} ms{glass}, " +
						$"drawn off screen in {shownAt - readyAt} ms){OpenTiming.FormatDuration(elapsed)}");
				}
				Launcher.ReportSlowHover("Start", shownAt - openedAt);
			}
		}

		private const int OpenDurationMs = 200;
		private const int CloseDurationMs = 150;
		private const double SlideDistanceDip = 24.0;
		private const double MaxFrameDeltaMs = 25.0;
		private const int AnimationTimeoutMarginMs = 300;

		private sealed class AppLauncherScrollAnimation(AppLauncherPanel panel, int epoch, PixelRect from,
			PixelRect target, int durationMs, bool opening, Action? onCompleted)
		{
			private TimeSpan _lastFrameTime = TimeSpan.MinValue;
			private double _elapsedMs;

			internal void OnRendering(object? sender, EventArgs e)
			{
				TimeSpan frameTime = e is RenderingEventArgs rendering ? rendering.RenderingTime
					: TimeSpan.FromTicks(Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
				Advance(frameTime, false);
			}

			internal void OnTimeout(object? sender, EventArgs e) => Advance(TimeSpan.Zero, true);

			private void Advance(TimeSpan frameTime, bool finishImmediately)
			{
				if (epoch != panel._renderEpoch || (!finishImmediately && frameTime == _lastFrameTime))
					return;

				if (!finishImmediately && _lastFrameTime != TimeSpan.MinValue)
					_elapsedMs += Math.Clamp((frameTime - _lastFrameTime).TotalMilliseconds, 0.0, MaxFrameDeltaMs);
				_lastFrameTime = frameTime;
				double progress = finishImmediately ? 1.0 : Math.Clamp(_elapsedMs / durationMs, 0.0, 1.0);
				double eased = opening ? 1.0 - Math.Pow(1.0 - progress, 3.0) : progress * progress * progress;
				int left = (int)Math.Round(from.Left + (target.Left - from.Left) * eased);
				int top = (int)Math.Round(from.Top + (target.Top - from.Top) * eased);
				Win32NativeApi.SetWindowPos(panel.GetWindowHandle(), 0, left, top, 0, 0, 21u);
				panel.TraceStep($"frame y {top}");
				if (progress < 1.0)
					return;

				panel.TraceStep("landed", flush: true);
				panel.DetachRendering();
				onCompleted?.Invoke();
			}
		}

		private nint GetWindowHandle()
		{
			return new WindowInteropHelper(_window).Handle;
		}

		public void Show(AppSettings settings, StartAnchor anchor, StartActions startActions, OpenTiming timing, long openedAt)
		{
			var launch = new AppLaunchTiming { Launcher = this, RequestTiming = timing, OpenedAt = openedAt };
			if (_isHiding)
			{
				MoveWindowOffscreen();
			}
			EnsureWindowShown();
			_contentReady = false;
			_refreshPending = false;
			_refreshScheduled = false;
			_catalogWatchersPending = true;
			_settings = settings;
			_startActions = startActions;
			_anchor = anchor;
			_skipForegroundRestore = false;
			_autoCloseTimer.Stop();
			IsOpen = true;
			launch.ShowId = ++_showId;
			_stallWatchdog?.Dispose();
			_stallWatchdog = StallWatchdog.WatchOperation("Start");
			TraceStep("present", begin: true);
			_previousForegroundWindow = Win32NativeApi.GetForegroundWindow();
			ReloadCatalog();
			if (_usesBackdrop)
			{
				_rootBorder.BeginAnimation(UIElement.OpacityProperty, null);
				_rootBorder.Opacity = 0.0;
			}
			launch.TargetBounds = ComputeWindowRect();
			launch.IsFirstShow = !_hasShown;
			if (!WindowBackdrop.RefreshRegion(_window, launch.TargetBounds, launch.OnBackdropReady))
				launch.WaitForFrames();
			TraceStep("reads asked");
		}

		public void Hide()
		{
			if (!IsOpen)
				return;

			IsOpen = false;
			CancelEverythingSearch();
			_everythingRequestedQuery = "";
			_contentReady = false;
			_refreshPending = false;
			_catalogWatchersPending = false;
			_showId++;
			_stallWatchdog?.Dispose();
			_outsideClickTimer.Stop();
			_dismissAction?.Invoke();
			nint handle = GetWindowHandle();
			bool wasForeground = Win32NativeApi.GetForegroundWindow() == handle;
			_lastLauncherInputTick = Environment.TickCount64;
			if (wasForeground && !_skipForegroundRestore && _previousForegroundWindow != 0 &&
				_previousForegroundWindow != handle && Win32NativeApi.IsWindowVisible(_previousForegroundWindow))
				Win32NativeApi.SetForegroundWindow(_previousForegroundWindow);

			_autoCloseTimer.Start();
			if (_usesBackdrop && Win32NativeApi.GetWindowRect(handle, out NativeRect rect) && rect.Left > -8000)
			{
				var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
				_isHiding = true;
				WindowBackdrop.SetAimRegion(_window, bounds);
				_rootBorder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(120.0)));
				AnimateWindowPosition(bounds, OffsetRectForAnchor(bounds), CloseDurationMs, false, MoveWindowOffscreen);
			}
			else
			{
				MoveWindowOffscreen();
			}
		}

		private void MoveWindowOffscreen()
		{
			DetachRendering();
			_isHiding = false;
			Win32NativeApi.SetWindowPos(GetWindowHandle(), 0, OffscreenCoordinate, OffscreenCoordinate, 0, 0, 21u);
			WindowBackdrop.Detach(_window);
		}

		private PixelRect OffsetRectForAnchor(PixelRect bounds)
		{
			int offset = (int)Math.Round(SlideDistanceDip * GetAnchorDpiScale(_anchor));
			return _anchor.Edge switch
			{
				IslandSide.Left => new PixelRect(bounds.Left - offset, bounds.Top, bounds.Width, bounds.Height),
				IslandSide.Right => new PixelRect(bounds.Left + offset, bounds.Top, bounds.Width, bounds.Height),
				IslandSide.Top => new PixelRect(bounds.Left, bounds.Top - offset, bounds.Width, bounds.Height),
				_ => new PixelRect(bounds.Left, bounds.Top + offset, bounds.Width, bounds.Height),
			};
		}

		private void AnimateWindowPosition(PixelRect from, PixelRect targetRect, int durationMs, bool opening, Action? onCompleted)
		{
			DetachRendering();
			var animation = new AppLauncherScrollAnimation(this, _renderEpoch, from, targetRect, durationMs, opening, onCompleted);
			_renderingHandler = animation.OnRendering;
			CompositionTarget.Rendering += _renderingHandler;
			_frameTimeoutTimer = new DispatcherTimer(DispatcherPriority.Normal)
			{
				Interval = TimeSpan.FromMilliseconds(durationMs + AnimationTimeoutMarginMs)
			};
			_frameTimeoutTimer.Tick += animation.OnTimeout;
			_frameTimeoutTimer.Start();
		}

		private void TraceStep(string step, bool begin = false, bool flush = false)
		{
			if (!TaskbarActivator.LoopDebugEnabled)
				return;
			if (begin)
			{
				_traceSteps = [];
				_traceStopwatch = Stopwatch.StartNew();
			}
			if (_traceSteps is not { } steps || _traceStopwatch is not { } clock)
				return;

			steps.Add($"{clock.Elapsed.TotalMilliseconds:0.0} {step}");
			if (flush)
			{
				_traceSteps = null;
				AppLogger.Log("Start trace: " + string.Join("; ", steps));
			}
		}

		private void DetachRendering()
		{
			_renderEpoch++;
			if (_renderingHandler is { } handler)
				CompositionTarget.Rendering -= handler;
			_renderingHandler = null;
			_frameTimeoutTimer?.Stop();
			_frameTimeoutTimer = null;
		}

		public void Close()
		{
			if (!_window.Dispatcher.CheckAccess())
			{
				try
				{
					_window.Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)Close);
				}
				catch (InvalidOperationException)
				{
					// The WPF dispatcher is already shutting down.
				}
				return;
			}
			DetachRendering();
			_isHiding = false;
			IsOpen = false;
			_showId++;
			_stallWatchdog?.Dispose();
			_window.Close();
		}

		private void HideWithoutForegroundRestore()
		{
			_skipForegroundRestore = true;
			Hide();
		}

		private PixelRect ComputeWindowRect()
		{
			double anchorScale = GetAnchorDpiScale(_anchor);
			double windowScale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
			int margin = (int)Math.Round(12.0 * anchorScale);
			int availableWidth = _anchor.Edge switch
			{
				IslandSide.Left => _anchor.ScreenRight - _anchor.BarRight,
				IslandSide.Right => _anchor.BarLeft - _anchor.ScreenLeft,
				_ => _anchor.ScreenRight - _anchor.ScreenLeft
			};
			int availableHeight = (_anchor.Edge is IslandSide.Left or IslandSide.Right ? _anchor.ScreenBottom : _anchor.BarTop)
				- (_anchor.MenuBottom ?? _anchor.ScreenTop);
			int width = (int)Math.Min(Math.Round(LauncherWidth * _uiScale * anchorScale), availableWidth - 2 * margin);
			int height = (int)Math.Min(Math.Round(LauncherHeight * _uiScale * anchorScale), availableHeight - 2 * margin);
			_window.Width = width / windowScale;
			_window.Height = height / windowScale;
			return ComputeStartMenuBounds(_anchor, width, height, margin);
		}

		private static double GetAnchorDpiScale(StartAnchor anchor)
		{
			nint monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint
			{
				X = (anchor.ScreenLeft + anchor.ScreenRight) / 2,
				Y = (anchor.ScreenTop + anchor.ScreenBottom) / 2
			}, 2u);
			if (monitor == 0 || Win32NativeApi.GetDpiForMonitor(monitor, 0, out var dpi, out _) != 0 || dpi == 0)
				return 1.0;
			return dpi / 96.0;
		}

		private void MoveWindowToRect(PixelRect bounds)
		{
			Win32NativeApi.SetWindowPos(GetWindowHandle(), Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, 0, 0, 17u);
		}

		private void RevealLauncherContent()
		{
			if (!_usesBackdrop)
			{
				_rootBorder.Opacity = 1.0;
				return;
			}
			_rootBorder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(OpenDurationMs))
			{
				EasingFunction = new CubicEase
				{
					EasingMode = EasingMode.EaseOut
				}
			});
		}

		private void DismissOnOutsideClick()
		{
			int buttons = ReadMouseButtonMask();
			int pressed = buttons & ~_previousMouseButtons;
			_previousMouseButtons = buttons;
			if (pressed != 0 && !_launcherDragActive && IsOpen && Win32NativeApi.GetCursorPos(out PixelPoint cursor) &&
				Win32NativeApi.GetAncestor(Win32NativeApi.WindowFromPoint(cursor), 2u) != GetWindowHandle())
				Hide();
		}
}
