namespace Glimbar.Core.Widgets.Data;

public static class VolumeScale
{
	private const float DefaultDpi = 96f;

	public static float NormalizeVolume(uint raw) => raw == 0 ? 1f : raw / DefaultDpi;

	public static float ToPercent(float value, int max) => value * 100f / max;
}
