using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private sealed class LoopDiagnostics
	{
		private readonly bool _enabled = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		private readonly List<double> _presentationGaps = [];
		private readonly double _reportInterval;
		private readonly double _retargetInterval;
		private double _nextReport, _nextRetarget, _deviceLossAt;
		private double _lastPresentationMs, _drawTimeMs, _longestPhaseMs;
		private long _workPhaseStart;
		private static readonly string[] WorkPhaseNames =
		[
			"pending", "frame", "occlusion", "placement+pointer", "warmup", "island-anims",
			"bar-pre", "bar-bars", "bar-inputs", "bar-anim", "alt-tab+graphics", "sync",
			"wallpaper+clock", "desktop-widgets", "render-islands", "render-bars", "render-ring", "tail",
			"frame-stall", "frame-focus", "frame-locks", "frame-reminders", "bar-capture"
		];
		private readonly double[] _workPhaseMs = new double[WorkPhaseNames.Length];
		private double _workTotalMs;
		private int _passes, _frames, _skips;
		private long _start, _messagesDone, _syncStart, _previousMark, _syncEnd;
		private string _longestPhase = "";

		public LoopDiagnostics(double now)
		{
			_reportInterval = double.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG_SECONDS"), CultureInfo.InvariantCulture, out var interval) && interval >= 1 ? interval : 10;
			_nextReport = now + _reportInterval;
			_retargetInterval = double.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_TEST_RETARGET"), CultureInfo.InvariantCulture, out var retarget) ? retarget : 0;
			_nextRetarget = now + 10;
			_deviceLossAt = Environment.GetEnvironmentVariable("GLIMBAR_TEST_DEVICE_LOSS") == "1" ? now + 8 : double.MaxValue;
		}

		public void ApplyTestScenarios(IslandController app)
		{
			double now = app._uptimeStopwatch.Elapsed.TotalSeconds;
			if (_retargetInterval > 0 && now > _nextRetarget)
			{
				_nextRetarget = now + _retargetInterval;
				bool bars = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RETARGET_SETTING") == "bars";
				app._pendingSettingsUpdates.Enqueue(settings => bars
					? settings with { OverlayBars = !settings.OverlayBars }
					: settings with { GamerOverlay = !settings.GamerOverlay });
				AppLogger.Log("Test: " + (bars ? "usage bars" : "Game strip") + " switched");
			}
			if (now > _deviceLossAt)
			{
				_deviceLossAt = double.MaxValue;
				app.IslandWindow.CompositionRenderer.SimulateDeviceLoss();
				foreach (var bar in app.GetTaskbarOverlays())
					bar.SimulateDeviceLoss();
			}
		}

		public void BeginPass()
		{
			if (_enabled)
				_start = _workPhaseStart = Stopwatch.GetTimestamp();
		}

		public void WorkPhase(int phase)
		{
			if (!_enabled)
				return;
			long now = Stopwatch.GetTimestamp();
			double elapsed = Milliseconds(_workPhaseStart, now);
			_workPhaseStart = now;
			_workTotalMs += elapsed;
			if ((uint)phase < (uint)_workPhaseMs.Length)
				_workPhaseMs[phase] += elapsed;
		}

		public void AfterMessages(IslandController app)
		{
			if (!_enabled)
				return;
			_messagesDone = Stopwatch.GetTimestamp();
			_passes++;
			double now = app._uptimeStopwatch.Elapsed.TotalSeconds;
			if (now < _nextReport)
				return;

			var window = app.IslandWindow;
			string gaps = "";
			if (_presentationGaps.Count > 0)
			{
				_presentationGaps.Sort();
				int count = _presentationGaps.Count;
				double average = _frames == 0 ? 0 : _drawTimeMs / _frames;
				gaps = $" gaps p50={_presentationGaps[count / 2]:0.0} p95={_presentationGaps[(int)(count * 0.95)]:0.0} max={_presentationGaps[^1]:0.0} ms, draw {average:0.00} ms,";
			}
			string workPhases = "";
			int passes = Math.Max(1, _passes);
			for (int index = 0; index < _workPhaseMs.Length; index++)
			{
				if (_workPhaseMs[index] > 0)
					workPhases += (workPhases.Length > 0 ? ", " : "") + $"{WorkPhaseNames[index]} {_workPhaseMs[index] / passes:0.000}";
			}
			AppLogger.Log($"loop: {_passes / _reportInterval:0.0} iterations/s, {_frames / _reportInterval:0.0} renders/s, {_skips} skipped,{gaps}" +
				$" mode={window.PanelController.Mode} panel={window.PanelController.CurrentPanel} gc0={GC.CollectionCount(0)} gc2={GC.CollectionCount(2)}" +
				$" mem={GC.GetTotalMemory(false) / 1048576}MB quiet={now - app._lastInteractionAt:0}s overlay={window.PanelController.OverlayActive}" +
				$" animating={window.PanelController.IsAnimating}/{window.Renderer.NeedsRedraw} live={(window.Renderer.NeedsAnimationFrame ? window.Renderer.AnimationRequester : "no")}" +
				$" stats={app.NeedsSystemStats()} obs={app._obsClient.ObsState.Active} downloads={app._downloadFolderWatcher.NeedsPolling()}" +
				$" call={app._activeDurationTracker.IsSessionActive} timer={app._focusTimer.IsRunning()} hidden={window.IsHidden}" +
				$" work={_workTotalMs / passes:0.000}ms/pass [{workPhases}]");
			_workTotalMs = 0;
			Array.Clear(_workPhaseMs);
			_drawTimeMs = 0;
			_presentationGaps.Clear();
			_passes = _frames = _skips = 0;
			_nextReport += _reportInterval;
		}

		public void BeginSync()
		{
			if (!_enabled)
				return;
			_syncStart = _previousMark = Stopwatch.GetTimestamp();
			_longestPhaseMs = 0;
			_longestPhase = "";
		}

		public void Mark(IslandController app, string phase)
		{
			app.LogMemoryGrowth(phase);
			if (!_enabled)
				return;
			long timestamp = Stopwatch.GetTimestamp();
			double elapsed = Milliseconds(_previousMark, timestamp);
			if (elapsed > _longestPhaseMs)
			{
				_longestPhaseMs = elapsed;
				_longestPhase = phase;
			}
			_previousMark = timestamp;
		}

		public void EndSync()
		{
			if (_enabled)
				_syncEnd = Stopwatch.GetTimestamp();
		}

		public void RecordSkippedFrame() => _skips++;

		public void RecordDrawTime(long start)
		{
			if (_enabled)
				_drawTimeMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
		}

		public void RecordPresentation(double nowMs)
		{
			if (!_enabled)
				return;
			_frames++;
			if (_lastPresentationMs > 0 && nowMs - _lastPresentationMs < 500)
				_presentationGaps.Add(nowMs - _lastPresentationMs);
			_lastPresentationMs = nowMs;
		}

		private static double Milliseconds(long start, long end) => (end - start) * 1000.0 / Stopwatch.Frequency;

		public void EndPass(IslandController app, bool island, bool bar, bool ring)
		{
			if (!_enabled || Stopwatch.GetElapsedTime(_start).TotalMilliseconds <= 40)
				return;
			long end = Stopwatch.GetTimestamp();
			var window = app.IslandWindow;
			AppLogger.Log($"slow pass {Milliseconds(_start, end):0} ms: messages {Milliseconds(_start, _messagesDone):0}, " +
				$"work+input+models {Milliseconds(_messagesDone, _syncStart):0}, sync {Milliseconds(_syncStart, _syncEnd):0} " +
				$"(most in {_longestPhase} {_longestPhaseMs:0}), draw {Milliseconds(_syncEnd, end):0} " +
				$"[island {(island ? window.CompositionRenderer.DescribeFrameTimings() : "no frame")}] " +
				$"[bar {(bar ? app._primaryTaskbarOverlay?.FrameTimings : "no frame")}] [ring {(ring ? app._ringController?.DescribeFrameTimings() : "no frame")}] " +
				$"(panel={window.PanelController.CurrentPanel} mode={window.PanelController.Mode})");
		}
	}
}
