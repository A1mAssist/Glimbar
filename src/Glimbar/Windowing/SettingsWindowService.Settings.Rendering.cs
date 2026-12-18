using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.UiSupport;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class FirstDrawTracker
	{
		internal required SettingsWindowService Owner;

		public int RenderedFrameCount;

		internal void OnRendering(object? sender, EventArgs e)
		{
			if (++RenderedFrameCount >= 3)
			{
				CompositionTarget.Rendering -= OnRendering;
				Owner.LogSettingsPageMetrics("it has drawn");
			}
		}
	}

	private void AttachSoftwareRenderingFallback(Window window)
	{
		window.SourceInitialized += delegate
		{
			if (_windowRenderingService.SoftwareRenderingFallback)
			{
				HwndTarget? hwndTarget = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.CompositionTarget;
				if (hwndTarget != null)
				{
					hwndTarget.RenderMode = RenderMode.SoftwareOnly;
				}
			}
		};
		if (_windowRenderingService.SoftwareRenderingFallback)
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
			hasRendered = !_windowRenderingService.TestSettingsNotDrawn;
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
					if (_settingsWindow == window && window.IsVisible && WpfErrorClassifier.IsStallTimeout(hasRendered, timeSpan, _windowRenderingService.SoftwareRenderingFallback))
					{
						_windowRenderingService.FallbackToSoftwareRendering($"no first frame {timeSpan.TotalSeconds:0.0} s after it showed");
					}
				};
				stallTimer.Start();
			}
		};
	}

	private void LogSettingsPageMetrics(string label)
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

	private void TrackFirstDraw()
	{
		if (!_testSettingsHandback) return;
		var tracker = new FirstDrawTracker { Owner = this, RenderedFrameCount = 0 };
		CompositionTarget.Rendering += tracker.OnRendering;
	}

	private void TrimWorkingSet()
	{
		Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
	}

}
