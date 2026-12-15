using System;

namespace Glimbar.Core.Common;

public record struct BarReveal(double Progress, bool Up)
{
	public const double RevealSeconds = 0.22;
	public const double HideSeconds = 0.16;
	public const double MaxFrameDeltaSeconds = 1.0 / 30.0;

	public static BarReveal CreateFullyShown() => new(1, true);

	public static BarReveal RevealStart => new(0, true);

	public bool Moving => Up ? Progress < 1 : Progress > 0;
	public bool Gone => !Up && Progress <= 0;

	public float Hidden
	{
		get
		{
			double remaining = 1 - Math.Clamp(Progress, 0, 1);
			return (float)(remaining * remaining * remaining);
		}
	}

	public BarReveal StartShowing(bool animate) => animate ? this with { Up = true } : CreateFullyShown();

	public BarReveal StartHiding(bool animate) => animate ? this with { Up = false } : new BarReveal(0, false);

	public BarReveal Advance(double deltaSeconds)
	{
		if (!Moving || deltaSeconds is not > 0)
			return this;

		double step = Math.Min(deltaSeconds, MaxFrameDeltaSeconds);
		double progress = Up ? Math.Min(1, Progress + step / RevealSeconds) : Math.Max(0, Progress - step / HideSeconds);
		return new BarReveal(progress, Up);
	}

	public int GetFadedHeight(int fullHeight) => (int)MathF.Round(Hidden * Math.Max(0, fullHeight));
}
