using System;
using System.Runtime.CompilerServices;

namespace Glimbar.Core.UiSupport;

public sealed record FrameTally
{
	public int Count { get; set; }

	public double TotalMs { get; set; }

	public double SlowestMs { get; set; }

	public int OverBudget { get; set; }

	public int Gaps { get; set; }

	public double GapsMs { get; set; }

	public double LongestGapMs { get; set; }

	public int Pauses { get; set; }

	public double PausesMs { get; set; }

	public const double PauseThresholdMs = 250.0;

	public const double OverBudgetThresholdMs = 20.0;

	public static FrameTally Empty { get; } = new FrameTally(0, 0.0, 0.0, 0);

	public const double MinimumGapRate = 40.0;

	public const double BelowTargetRatio = 0.75;

	public FrameTally(int count, double totalMs, double slowestMs, int overBudget)
	{
		this.Count = count;
		this.TotalMs = totalMs;
		this.SlowestMs = slowestMs;
		this.OverBudget = overBudget;

	}

	public FrameTally AddFrame(double frameMs)
	{
		if (!double.IsNaN(frameMs) && !(frameMs < 0.0))
		{
			return new FrameTally(Count + 1, TotalMs + frameMs, Math.Max(SlowestMs, frameMs), OverBudget + ((frameMs > 20.0) ? 1 : 0));
		}
		return this;
	}

	public double AverageMs
	{
		get
		{
			if (Count != 0)
			{
				return TotalMs / (double)Count;
			}
			return 0.0;
		}
	}

	public FrameTally AddStall(double stallMs)
	{
		if (!double.IsNaN(stallMs) && !(stallMs <= 0.0))
		{
			if (!(stallMs > 250.0))
			{
				FrameTally withGap = this with { };
				withGap.Gaps = Gaps + 1;
				withGap.GapsMs = GapsMs + stallMs;
				withGap.LongestGapMs = Math.Max(LongestGapMs, stallMs);
				return withGap;
			}
			FrameTally withPause = this with { };
			withPause.Pauses = Pauses + 1;
			withPause.PausesMs = PausesMs + stallMs;
			return withPause;
		}
		return this;
	}

	public double FramesPerSecond
	{
		get
		{
			if (Gaps != 0 && !(GapsMs <= 0.0))
			{
				return 1000.0 * (double)Gaps / GapsMs;
			}
			return 0.0;
		}
	}

	public bool Stuttered
	{
		get
		{
			if (Count >= 5)
			{
				if (!(AverageMs > 20.0) && OverBudget * 4 < Count)
				{
					if (Gaps >= 5)
					{
						return FramesPerSecond < 40.0;
					}
					return false;
				}
				return true;
			}
			return false;
		}
	}

	public bool IsBelowTarget(double targetFps)
	{
		if (Gaps >= 5 && targetFps > 0.0 && FramesPerSecond > 0.0)
		{
			return FramesPerSecond < targetFps * 0.75;
		}
		return false;
	}

	public bool IsDegraded(double targetFps)
	{
		if (!Stuttered)
		{
			return IsBelowTarget(targetFps);
		}
		return true;
	}

	public string Describe()
	{
		return FormattableString.Invariant(FormattableStringFactory.Create("{0} frames, {1:0.0} ms on average, slowest {2:0.0} ms, {3} over {4:0} ms", Count, AverageMs, SlowestMs, OverBudget, 20.0)) + ((Gaps == 0) ? "" : FormattableString.Invariant(FormattableStringFactory.Create(", {0:0} a second while moving (longest gap {1:0} ms)", FramesPerSecond, LongestGapMs))) + ((Pauses == 0) ? "" : FormattableString.Invariant(FormattableStringFactory.Create(", {0} pause(s) over {1:0} ms ({2:0.0} s)", Pauses, 250.0, PausesMs / 1000.0)));
	}

	public void Deconstruct(out int count, out double totalMs, out double slowestMs, out int overBudget)
	{
		count = Count;
		totalMs = TotalMs;
		slowestMs = SlowestMs;
		overBudget = OverBudget;
	}
}
