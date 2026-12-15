using System;
using Glimbar.Core.Diagnostics;

namespace Glimbar.Core.UiSupport;

public static class OverlayStripMetrics
{
	public const float MinimumWidth = 76f;

	public const float HorizontalPadding = 14f;

	public const float ItemSpacing = 12f;

	public const float ResourceBadgeWidth = 30f;

	public static readonly OverlayItem[] DisplayOrder = new OverlayItem[8]
	{
		OverlayItem.Fps,
		OverlayItem.Frametime,
		OverlayItem.Cpu,
		OverlayItem.Gpu,
		OverlayItem.Ram,
		OverlayItem.Network,
		OverlayItem.Upload,
		OverlayItem.Clock
	};

	public static readonly OverlayItem[] TrimOrder = new OverlayItem[8]
	{
		OverlayItem.Upload,
		OverlayItem.Network,
		OverlayItem.Clock,
		OverlayItem.Frametime,
		OverlayItem.Ram,
		OverlayItem.Gpu,
		OverlayItem.Cpu,
		OverlayItem.Fps
	};

	private static readonly (OverlayItem Item, float Width)[] _itemWidths = new (OverlayItem, float)[8]
	{
		(OverlayItem.Fps, 48f),
		(OverlayItem.Frametime, 112f),
		(OverlayItem.Cpu, 58f),
		(OverlayItem.Gpu, 58f),
		(OverlayItem.Ram, 60f),
		(OverlayItem.Network, 84f),
		(OverlayItem.Upload, 84f),
		(OverlayItem.Clock, 36f)
	};

	private const float _cpuGpuExtension = 36f;

	private const float _clockExtension = 22f;

	public static bool IsMetricItem(OverlayItem item)
	{
		if (item == OverlayItem.Cpu || item == OverlayItem.Gpu || item == OverlayItem.Ram)
		{
			return true;
		}
		return false;
	}

	public static float MeasureWidth(OverlayItem item, bool includeCpu = false, bool includeGpu = false, bool includeClock = false, bool includeResourceBadge = false)
	{
		return MeasureWidthCore(item, includeResourceBadge, (OverlayItem overlayItem) => GetItemWidth(overlayItem, includeCpu, includeGpu, includeClock));
	}

	public static float MeasureWidthWithBadge(OverlayItem item, bool includeResourceBadge)
	{
		return MeasureWidth(item, true, true, true, includeResourceBadge);
	}

	public static float MeasureWidthCore(OverlayItem item, bool includeResourceBadge, Func<OverlayItem, float> measureItem)
	{
		if (!HasAnyItem(item))
		{
			return 0f;
		}
		float totalWidth = 28f;
		int visibleCount = 0;
		foreach (OverlayItem visibleItem in DisplayOrder)
		{
			if (item.HasFlag(visibleItem))
			{
				totalWidth += measureItem(visibleItem) + ((includeResourceBadge && IsMetricItem(visibleItem)) ? 30f : 0f);
				visibleCount++;
			}
		}
		totalWidth += 12f * (float)Math.Max(0, visibleCount - 1);
		return MathF.Max(76f, totalWidth);
	}

	public static StripPlan PlanStrip(OverlayItem item, bool includeResourceBadge, Func<OverlayItem, float> measureItem, float availableWidth)
	{
		item &= OverlayItem.All;
		if (!HasAnyItem(item))
		{
			return StripPlan.Empty;
		}
		if (includeResourceBadge && MeasureWidthCore(item, true, measureItem) <= availableWidth + 0.5f)
		{
			return new StripPlan(item, true, MeasureWidthCore(item, true, measureItem));
		}
		OverlayItem visibleItems = item;
		foreach (OverlayItem itemToRemove in TrimOrder)
		{
			float stripWidth = MeasureWidthCore(visibleItems, false, measureItem);
			if (stripWidth <= availableWidth + 0.5f)
			{
				return new StripPlan(visibleItems, false, stripWidth);
			}
			OverlayItem trimmedItems = visibleItems & ~itemToRemove;
			if (!HasAnyItem(trimmedItems))
			{
				break;
			}
			visibleItems = trimmedItems;
		}
		return new StripPlan(visibleItems, false, MeasureWidthCore(visibleItems, false, measureItem));
	}

	private static float GetItemWidth(OverlayItem item, bool includeCpu, bool includeGpu, bool includeClock)
	{
		float width = 0f;
		(OverlayItem, float)[] entries = _itemWidths;
		for (int index = 0; index < entries.Length; index++)
		{
			var (candidate, baseWidth) = entries[index];
			if (candidate == item)
			{
				width = baseWidth;
			}
		}
		if ((item == OverlayItem.Cpu) & includeCpu)
		{
			width += 36f;
		}
		if ((item == OverlayItem.Gpu) & includeGpu)
		{
			width += 36f;
		}
		if ((item == OverlayItem.Clock) & includeClock)
		{
			width += 22f;
		}
		return width;
	}

	public static bool HasAnyItem(OverlayItem item)
	{
		return item != OverlayItem.None;
	}

	public static bool HasFrameMetrics(OverlayItem item)
	{
		return (item & (OverlayItem.Fps | OverlayItem.Frametime)) != 0;
	}

	public static bool HasResourceMetrics(OverlayItem item)
	{
		return (item & (OverlayItem.Cpu | OverlayItem.Gpu | OverlayItem.Ram | OverlayItem.Network | OverlayItem.Upload)) != 0;
	}

	public static OverlayItem ComposeFlags(bool fps, bool frametime, bool cpu, bool gpu, bool ram, bool network, bool clock = false, bool upload = false)
	{
		return (OverlayItem)((fps ? 1 : 0) | (upload ? 128 : 0) | (frametime ? 2 : 0) | (cpu ? 4 : 0) | (gpu ? 8 : 0) | (ram ? 16 : 0) | (clock ? 64 : 0) | (network ? 32 : 0));
	}
}
