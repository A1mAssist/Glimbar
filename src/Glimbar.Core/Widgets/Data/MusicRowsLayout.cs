using System;

namespace Glimbar.Core.Widgets.Data;

public static class MusicRowsLayout
{
	public const float LayoutBreakpoint = 100f;

	public static MusicRows BuildCompact(float size) => size >= LayoutBreakpoint
		? new MusicRows(34f, 52f, 0f, size - 30f, 40f, 17f)
		: BuildSmallRows(size, 0f);

	public static MusicRows BuildExpanded(float size)
	{
		if (size < LayoutBreakpoint)
		{
			return BuildSmallRows(size, size - 3f);
		}
		float buttonsY = size - 22f;
		float lineY = buttonsY - 22f;
		return new MusicRows(lineY - 26f, lineY - 9f, lineY, buttonsY, 44f, 18f);
	}

	private static MusicRows BuildSmallRows(float size, float lineY)
	{
		float buttonsY = size - Math.Max(15f, size * 0.21f);
		return new MusicRows(size * 0.27f, size * 0.47f, lineY, buttonsY, 34f, 14f);
	}
}
