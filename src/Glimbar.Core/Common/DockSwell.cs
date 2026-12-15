using System.Collections.Generic;

namespace Glimbar.Core.Common;

public sealed record DockSwell
{
	public IReadOnlyList<float> Scales { get; set; }

	public IReadOnlyList<float> Offsets { get; set; }

	public IReadOnlyList<float> Widths { get; set; }

	public float Extra { get; set; }

	public float Peak { get; set; }

	public float Middle { get; set; }

	public DockSwell(IReadOnlyList<float> scales, IReadOnlyList<float> offsets, IReadOnlyList<float> widths, float extra, float peak = 0f, float middle = 0f)
	{
		this.Scales = scales;
		this.Offsets = offsets;
		this.Widths = widths;
		this.Extra = extra;
		this.Peak = peak;
		this.Middle = middle;

	}

	public void Deconstruct(
		out IReadOnlyList<float> scales,
		out IReadOnlyList<float> offsets,
		out IReadOnlyList<float> widths,
		out float extra,
		out float peak,
		out float middle)
	{
		scales = Scales;
		offsets = Offsets;
		widths = Widths;
		extra = Extra;
		peak = Peak;
		middle = Middle;
	}
}
