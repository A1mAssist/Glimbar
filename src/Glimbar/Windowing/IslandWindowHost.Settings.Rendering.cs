using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.UiSupport;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void AttachSoftwareRenderingFallback(Window window)
	{
		window.SourceInitialized += delegate
		{
			if (_softwareRenderingFallback)
			{
				HwndTarget? hwndTarget = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.CompositionTarget;
				if (hwndTarget != null)
				{
					hwndTarget.RenderMode = RenderMode.SoftwareOnly;
				}
			}
		};
		if (_softwareRenderingFallback)
		{
			return;
		}
		// ContentRendered belongs to the shell. Replacing its inner page and showing it again
		// does not raise another first-frame event, so only monitor until the first success.
		bool hasRendered = false;
		long shownAt = 0L;
		DispatcherTimer? stallTimer = null;
		window.ContentRendered += delegate
		{
			hasRendered = !_testSettingsNotDrawn;
			if (hasRendered)
			{
				stallTimer?.Stop();
			}
		};
		window.IsVisibleChanged += (object obj, DependencyPropertyChangedEventArgs propertyChangedEvent) =>
		{
			if (propertyChangedEvent.NewValue is false)
			{
				stallTimer?.Stop();
				shownAt = 0;
			}
			else if (shownAt == 0 && !hasRendered)
			{
				shownAt = Environment.TickCount64;
				stallTimer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher)
				{
					Interval = WpfErrorClassifier.StallTimeout
				};
				stallTimer.Tick += delegate
				{
					stallTimer.Stop();
					TimeSpan timeSpan = TimeSpan.FromMilliseconds(Environment.TickCount64 - shownAt);
					if (_settingsWindow == window && window.IsVisible && WpfErrorClassifier.IsStallTimeout(hasRendered, timeSpan, _softwareRenderingFallback))
					{
						FallbackToSoftwareRendering($"no first frame {timeSpan.TotalSeconds:0.0} s after it showed");
					}
				};
				stallTimer.Start();
			}
		};
	}

	private static bool IsWpfRenderingError(Exception error)
	{
		for (Exception? exception = error; exception != null; exception = exception.InnerException)
		{
			if (WpfErrorClassifier.IsKnownStallException(exception.HResult, exception.Message))
			{
				return true;
			}
		}
		return false;
	}

	private static void FallbackToSoftwareRendering(string reason)
	{
		if (_softwareRenderingFallback)
		{
			return;
		}
		_softwareRenderingFallback = true;
		AppLogger.Log("Settings: " + reason + "; using software rendering");
		RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		Window? failedWindow = _settingsWindow;
		// Rendering errors can arrive after Close or from another window on this dispatcher.
		bool reopen = failedWindow is { IsVisible: true } || _settingsRefreshPending;
		if (failedWindow != null)
		{
			_settingsWindow = null;
			_settingsContentHost = null;
			_settingsAppearanceKey = default;
			_previousSettingsWindow = null;
			_settingsRefreshPending = false;
			try
			{
				CloseSettingsWindowShell(failedWindow);
			}
			catch (InvalidOperationException exception)
			{
				AppLogger.Log("Settings: the window that did not draw would not close: " + exception.Message);
			}
			if (!reopen)
				ReleaseSettingsContent();
		}
		if (reopen && _settingsContextSnapshot is { } snapshot)
		{
			var (settings, context, update) = snapshot;
			BuildAndShowSettingsWindow(settings, context, update);
		}
	}

	private static void LogSettingsPageMetrics(string label)
	{
		// Trimming the whole process here evicts the very pages the UI is about to draw.
		// Normal cleanup is scheduled by WindowReleased once the application is idle.
		if (_testSettingsHandback)
		{
			long previousBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
			Stopwatch stopwatch = Stopwatch.StartNew();
			TrimWorkingSet();
			AppLogger.Log($"Settings: {label}: {previousBytes / 1048576.0:0} MB, {ProcessMemoryReader.GetPrivateWorkingSetBytes() / 1048576.0:0} MB after handing back ({stopwatch.ElapsedMilliseconds} ms)");
		}
	}

	private static void TrackFirstDraw()
	{
		if (!_testSettingsHandback) return;
		var tracker = new FirstDrawTracker { RenderedFrameCount = 0 };
		CompositionTarget.Rendering += tracker.OnRendering;
	}

	private static void TrimWorkingSet()
	{
		Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
	}

	private static void ReportSlowHover(string operation, long elapsedMs)
	{
		_hoverStreak = HoverIntentPolicy.AdvanceStreak(_hoverStreak, _testSlowDrawing ? Math.Max(elapsedMs, 5000L) : elapsedMs);
		if (HoverIntentPolicy.HasSustainedIntent(_hoverStreak, _softwareRenderingFallback))
		{
			_softwareRenderingFallback = true;
			AppLogger.Log($"Drawing: {operation} waited {elapsedMs} ms to be drawn, the second in a row; Glimbar's windows are drawn by the processor from now on (the graphics driver keeps them waiting)");
			RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		}
	}
}
