namespace Glimbar.Core.Taskbar.Model;

public record struct QuickSlotGeometry(float Inset, float Glyph, float Gap,
	float BatteryGlyph = 24f, float BatteryLabelGap = 4f, float BatteryTextWidth = 31f)
{
	public float GetGlyphOffset(int index) => Inset + (float)index * (Glyph + Gap);

	public float GetGlyphWidth(int index) => index == (int)QuickPart.Battery ? BatteryGlyph : Glyph;

	public float GetBatteryLabelOffset() => GetGlyphOffset((int)QuickPart.Battery) + BatteryGlyph + BatteryLabelGap;

	public float GetStatusWidth(bool hasBattery) => hasBattery
		? GetBatteryLabelOffset() + BatteryTextWidth + Inset
		: GetGlyphOffset((int)QuickPart.Volume) + Glyph + Inset;

	public QuickPart HitTestPart(float x, bool hasBattery)
	{
		int lastPartIndex = hasBattery ? (int)QuickPart.Battery : (int)QuickPart.Volume;
		for (int index = 0; index < lastPartIndex; index++)
		{
			float midpoint = GetGlyphOffset(index) + GetGlyphWidth(index) + Gap / 2f;
			if (x < midpoint)
			{
				return (QuickPart)index;
			}
		}
		return (QuickPart)lastPartIndex;
	}
}
