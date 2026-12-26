using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace Glimbar.App.Features.Diagnostics;

internal enum IslandTransition { Other, Opening, Closing }

// Keep only durations and fixed categories. Never retain window, input or log data.
internal readonly record struct FrameTiming(
	double BeforeInputMs, double InputMs, double AnimationMs, double TaskbarAndServicesMs,
	double ModelsAndWidgetsMs, double PrepareMs, double PacingMs, double GpuWaitMs,
	double RecordMs, double FlushMs, double PresentMs, double BudgetMs, IslandTransition Transition, bool Christmas)
{
	public double InputToPresentMs => InputMs + AnimationMs + TaskbarAndServicesMs + ModelsAndWidgetsMs +
		PrepareMs + PacingMs + GpuWaitMs + RecordMs + FlushMs + PresentMs;
	public double FrameMs => BeforeInputMs + InputToPresentMs;
}

internal sealed record FramePercentiles(int Count, double P95, double P99);

internal sealed record FrameTimingReport(FramePercentiles FrameMs, FramePercentiles InputToPresentMs,
	FramePercentiles? OpeningMs, FramePercentiles? ClosingMs, FramePercentiles? ChristmasMs, FrameTiming[] SlowFrames);

internal sealed class FrameTimingLog
{
	internal const int Capacity = 600;
	private readonly Lock _gate = new();
	private readonly FrameTiming[] _frames = new FrameTiming[Capacity];
	private int _next, _count;

	internal void Record(in FrameTiming frame)
	{
		lock (_gate)
		{
			_frames[_next] = frame;
			_next = (_next + 1) % Capacity;
			_count = Math.Min(_count + 1, Capacity);
		}
	}

	internal FrameTimingReport? Snapshot()
	{
		FrameTiming[] frames;
		lock (_gate)
		{
			if (_count == 0) return null;
			frames = new FrameTiming[_count];
			int tail = _count - _next;
			Array.Copy(_frames, _next, frames, 0, tail);
			Array.Copy(_frames, 0, frames, tail, _next);
		}

		// Sorting and file I/O run only on explicit export, outside the render thread's lock.
		return new FrameTimingReport(
			Stats(frames.Select(f => f.FrameMs).ToArray())!,
			Stats(frames.Select(f => f.InputToPresentMs).ToArray())!,
			Stats(frames.Where(f => f.Transition == IslandTransition.Opening).Select(f => f.FrameMs).ToArray()),
			Stats(frames.Where(f => f.Transition == IslandTransition.Closing).Select(f => f.FrameMs).ToArray()),
			Stats(frames.Where(f => f.Christmas).Select(f => f.FrameMs).ToArray()),
			frames.Where(f => f.FrameMs > f.BudgetMs).ToArray());
	}

	private static FramePercentiles? Stats(double[] values)
	{
		if (values.Length == 0) return null;
		Array.Sort(values);
		double Rank(int percent) => values[(values.Length * percent - 1) / 100];
		return new FramePercentiles(values.Length, Rank(95), Rank(99));
	}

	internal bool Save(string directory)
	{
		if (Snapshot() is not { } report) return false;
		if (directory.Length == 0) throw new DirectoryNotFoundException();
		string path = Path.Combine(directory, $"Glimbar-frames-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
		using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
		JsonSerializer.Serialize(stream, report, AppJsonSerializerContext.Default.FrameTimingReport);
		return true;
	}
}
