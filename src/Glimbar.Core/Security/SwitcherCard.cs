using System.Collections.Generic;

namespace Glimbar.Core.Security;

public record struct SwitcherCard(int index, IReadOnlyList<(float X, float Y)> Corners, float light, float alpha, float depth)
{
	public int Index { get; set; } = index;

	public IReadOnlyList<(float X, float Y)> Corners { get; set; } = Corners;

	public float Light { get; set; } = light;

	public float Alpha { get; set; } = alpha;

	public float Depth { get; set; } = depth;

	public void Deconstruct(out int index, out IReadOnlyList<(float X, float Y)> Corners, out float light, out float alpha, out float depth)
	{
		index = Index;
		Corners = this.Corners;
		light = Light;
		alpha = Alpha;
		depth = Depth;
	}
}
