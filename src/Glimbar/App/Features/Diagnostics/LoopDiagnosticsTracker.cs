using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App.Features.Diagnostics;

internal readonly record struct LoopReportSample(
	string Mode,
	string Panel,
	bool OverlayActive,
	bool PanelAnimating,
	bool RendererNeedsRedraw,
	bool RendererNeedsAnimationFrame,
	string AnimationRequester,
	bool StatsNeeded,
	bool DownloadsPolling,
	bool ActiveDuration,
	bool FocusTimerRunning,
	bool IslandHidden,
	double QuietSeconds);

internal readonly record struct LoopSlowPassSample(
	string IslandFrameTimings,
	string TaskbarFrameTimings,
	string AltTabFrameTimings,
	string Panel,
	string Mode);

internal sealed class LoopDiagnosticsTracker
{
	private readonly bool _enabled = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
	private readonly List<double> _presentationGaps = [];
	private readonly double _reportInterval;
	private readonly double _retargetInterval;
	private readonly Func<double> _nowSeconds;
	private readonly Action<string> _logMemoryGrowth;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action _simulateDeviceLoss;
	private readonly Func<LoopReportSample> _reportSample;
	private readonly Func<bool, bool, bool, LoopSlowPassSample> _slowPassSample;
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
	private FrameTimingLog? _timings;
	private long _inputStart, _inputEnd, _animationEnd, _servicesEnd, _widgetsEnd;
	private string _longestPhase = "";

	internal LoopDiagnosticsTracker(
		double now,
		Func<double> nowSeconds,
		Action<string> logMemoryGrowth,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action simulateDeviceLoss,
		Func<LoopReportSample> reportSample,
		Func<bool, bool, bool, LoopSlowPassSample> slowPassSample)
	{
		_nowSeconds = nowSeconds;
		_logMemoryGrowth = logMemoryGrowth;
		_queueSettingsEdit = queueSettingsEdit;
		_simulateDeviceLoss = simulateDeviceLoss;
		_reportSample = reportSample;
		_slowPassSample = slowPassSample;
		_reportInterval = double.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG_SECONDS"), CultureInfo.InvariantCulture, out var interval) && interval >= 1 ? interval : 10;
		_nextReport = now + _reportInterval;
		_retargetInterval = double.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_TEST_RETARGET"), CultureInfo.InvariantCulture, out var retarget) ? retarget : 0;
		_nextRetarget = now + 10;
		_deviceLossAt = Environment.GetEnvironmentVariable("GLIMBAR_TEST_DEVICE_LOSS") == "1" ? now + 8 : double.MaxValue;
	}

	internal void ApplyTestScenarios()
	{
		double now = _nowSeconds();
		if (_retargetInterval > 0 && now > _nextRetarget)
		{
			_nextRetarget = now + _retargetInterval;
			bool bars = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RETARGET_SETTING") == "bars";
			_queueSettingsEdit(settings => bars
				? settings with { OverlayBars = !settings.OverlayBars }
				: settings with { GamerOverlay = !settings.GamerOverlay });
			AppLogger.Log("Test: " + (bars ? "usage bars" : "Game strip") + " switched");
		}
		if (now > _deviceLossAt)
		{
			_deviceLossAt = double.MaxValue;
			_simulateDeviceLoss();
		}
	}

	internal void BeginPass(FrameTimingLog? timings)
	{
		_timings = timings;
		if (_enabled || timings != null)
			_start = _workPhaseStart = Stopwatch.GetTimestamp();
	}

	internal void WorkPhase(int phase)
	{
		if (!_enabled && _timings == null) return;
		long now = _enabled ? Stopwatch.GetTimestamp() : 0;
		if (_timings != null)
		{
			long MarkTime() => _enabled ? now : Stopwatch.GetTimestamp();
			switch (phase)
			{
				case 1: _inputStart = MarkTime(); break; // Immediately before SampleLoopInput.
				case 4: _inputEnd = MarkTime(); break;
				case 5: _animationEnd = MarkTime(); break;
				case 10: _servicesEnd = MarkTime(); break;
				case 13: _widgetsEnd = MarkTime(); break;
			}
		}
		if (!_enabled) return;
		double elapsed = Milliseconds(_workPhaseStart, now);
		_workPhaseStart = now;
		_workTotalMs += elapsed;
		if ((uint)phase < (uint)_workPhaseMs.Length)
			_workPhaseMs[phase] += elapsed;
	}

	internal void AfterMessages()
	{
		if (!_enabled)
			return;
		_messagesDone = Stopwatch.GetTimestamp();
		_passes++;
		double now = _nowSeconds();
		if (now < _nextReport)
			return;

		LoopReportSample sample = _reportSample();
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
			$" mode={sample.Mode} panel={sample.Panel} gc0={GC.CollectionCount(0)} gc2={GC.CollectionCount(2)}" +
			$" mem={GC.GetTotalMemory(false) / 1048576}MB quiet={sample.QuietSeconds:0}s overlay={sample.OverlayActive}" +
			$" animating={sample.PanelAnimating}/{sample.RendererNeedsRedraw} live={(sample.RendererNeedsAnimationFrame ? sample.AnimationRequester : "no")}" +
			$" stats={sample.StatsNeeded} downloads={sample.DownloadsPolling}" +
			$" call={sample.ActiveDuration} timer={sample.FocusTimerRunning} hidden={sample.IslandHidden}" +
			$" work={_workTotalMs / passes:0.000}ms/pass [{workPhases}]");
		_workTotalMs = 0;
		Array.Clear(_workPhaseMs);
		_drawTimeMs = 0;
		_presentationGaps.Clear();
		_passes = _frames = _skips = 0;
		_nextReport += _reportInterval;
	}

	internal void BeginSync()
	{
		if (!_enabled)
			return;
		_syncStart = _previousMark = Stopwatch.GetTimestamp();
		_longestPhaseMs = 0;
		_longestPhase = "";
	}

	internal void Mark(string phase)
	{
		_logMemoryGrowth(phase);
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

	internal void EndSync()
	{
		if (_enabled)
			_syncEnd = Stopwatch.GetTimestamp();
	}

	internal void RecordSkippedFrame() => _skips++;

	internal void RecordDrawTime(long start)
	{
		if (_enabled)
			_drawTimeMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
	}

	internal void RecordPresentation(double nowMs, IslandWindow window, long drawStart, string motion, bool animating)
	{
		if (_timings != null)
		{
			var renderer = window.CompositionRenderer;
			// A recovered draw failure can return without presenting. Never reuse its previous timings.
			if (renderer.LastPresentationTimestamp < drawStart) return;
			var panel = window.PanelController;
			var transition = panel.Mode == IslandMode.Expanded && panel.Expansion < 1f ? IslandTransition.Opening :
				panel.Mode != IslandMode.Expanded && panel.Expansion > 0f ? IslandTransition.Closing : IslandTransition.Other;
			double budget = PerformanceProfile.GetFrameBudgetMs(motion, window.RefreshRate, renderer.SyncInterval,
				window.IsFullscreenOrGame, animating);
			double pipeline = renderer.FramePacingMs + renderer.GpuWaitMs + renderer.RecordMs + renderer.FlushMs + renderer.PresentMs;
			// Preparation includes any earlier islands on this pass. Present ends at DXGI, not display scanout.
			double prepare = Milliseconds(_widgetsEnd, renderer.LastPresentationTimestamp) - pipeline;
			_timings.Record(new FrameTiming(Milliseconds(_start, _inputStart), Milliseconds(_inputStart, _inputEnd),
				Milliseconds(_inputEnd, _animationEnd), Milliseconds(_animationEnd, _servicesEnd),
				Milliseconds(_servicesEnd, _widgetsEnd), Math.Max(0, prepare), renderer.FramePacingMs, renderer.GpuWaitMs,
				renderer.RecordMs, renderer.FlushMs, renderer.PresentMs, budget, transition, LightGarlandPainter.IsChristmasTheme(window.Renderer.Theme)));
		}
		if (!_enabled)
			return;
		_frames++;
		if (_lastPresentationMs > 0 && nowMs - _lastPresentationMs < 500)
			_presentationGaps.Add(nowMs - _lastPresentationMs);
		_lastPresentationMs = nowMs;
	}

	private static double Milliseconds(long start, long end) => (end - start) * 1000.0 / Stopwatch.Frequency;

	internal void EndPass(bool island, bool bar, bool ring)
	{
		if (!_enabled || Stopwatch.GetElapsedTime(_start).TotalMilliseconds <= 40)
			return;
		long end = Stopwatch.GetTimestamp();
		LoopSlowPassSample sample = _slowPassSample(island, bar, ring);
		AppLogger.Log($"slow pass {Milliseconds(_start, end):0} ms: messages {Milliseconds(_start, _messagesDone):0}, " +
			$"work+input+models {Milliseconds(_messagesDone, _syncStart):0}, sync {Milliseconds(_syncStart, _syncEnd):0} " +
			$"(most in {_longestPhase} {_longestPhaseMs:0}), draw {Milliseconds(_syncEnd, end):0} " +
			$"[island {sample.IslandFrameTimings}] " +
			$"[bar {sample.TaskbarFrameTimings}] [ring {sample.AltTabFrameTimings}] " +
			$"(panel={sample.Panel} mode={sample.Mode})");
	}
}
