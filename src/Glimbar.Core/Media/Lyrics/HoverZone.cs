using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct HoverZone(StageRect Island, bool Hovered, float Slack, float? SlimReach = null, StageRect? EdgeStrip = null)
{
	public bool Contains(float x, float y)
	{
		float slack = Hovered ? Slack : 0f;
		float top = Hovered ? MathF.Min(Island.Top, 0f) : Island.Top;
		float bottom = SlimReach is float reach ? Island.Top + reach : Island.Bottom;
		var bounds = new StageRect(Island.Left, top, Island.Right, bottom);
		return bounds.Inflate(slack).Contains(x, y) || EdgeStrip?.Inflate(slack).Contains(x, y) == true;
	}
}
