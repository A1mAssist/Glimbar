using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private float GetCardScale(CardPanelController controller)
	{
		return 1f + (OpenScale - 1f) * GetPanelExpansion(controller);
	}

	private static float GetPanelExpansion(CardPanelController controller)
	{
		return MathF.Max(controller.Expansion, controller.UsesLargeHud ? controller.HudProgress : 0f);
	}

	public float StagePadding => _metrics.StagePadding;

	private bool IsSideDocked() => Side is IslandSide.Left or IslandSide.Right;

	private SKPoint GetZoomOrigin(SKRect bounds, float stageWidth)
	{
		return Side switch
		{
			IslandSide.Left => new SKPoint(bounds.Left, bounds.MidY),
			IslandSide.Right => new SKPoint(bounds.Right, bounds.MidY),
			IslandSide.Bottom => new SKPoint(bounds.MidX, bounds.Bottom),
			_ => new SKPoint(stageWidth / 2f, bounds.Top),
		};
	}

	private static SKRect ScaleRectAbout(SKRect bounds, SKPoint origin, float scale)
	{
		if (scale == 1f)
			return bounds;
		float Zoom(float value, float center) => center + (value - center) * scale;
		return new SKRect(Zoom(bounds.Left, origin.X), Zoom(bounds.Top, origin.Y),
			Zoom(bounds.Right, origin.X), Zoom(bounds.Bottom, origin.Y));
	}

	private SKRect GetPanelRect(SKRect bounds, CardPanelController controller)
	{
		// Reveal the panel through the animated island without reflowing controls on every frame.
		SpringVector size = controller.PanelLayoutSize;
		return Side switch
		{
			IslandSide.Left => SKRect.Create(bounds.Left, bounds.MidY - size.Y / 2f, size.X, size.Y),
			IslandSide.Right => SKRect.Create(bounds.Right - size.X, bounds.MidY - size.Y / 2f, size.X, size.Y),
			IslandSide.Bottom => SKRect.Create(bounds.MidX - size.X / 2f, bounds.Bottom - size.Y, size.X, size.Y),
			_ => SKRect.Create(bounds.MidX - size.X / 2f, bounds.Top, size.X, size.Y),
		};
	}

	public SKRect GetIslandBounds(CardPanelController controller, float stageWidth)
	{
		SKRect bounds = GetUnscaledIslandBounds(controller, stageWidth);
		return ScaleRectAbout(bounds, GetZoomOrigin(bounds, stageWidth), GetCardScale(controller));
	}

	public SKRect GetCompactBounds(float width, float height, float gap, float stageWidth)
	{
		if (!IsSideDocked()) return SKRect.Create((stageWidth - width) / 2f, Side == IslandSide.Bottom ? StageHeight - gap - height : 0f, width, gap + height);
		float top = IslandEdgeGeometry.ClampPosition(SideCenterY, height, StageHeight, _metrics.SideMargin);
		float left = Side == IslandSide.Left ? StagePadding : stageWidth - StagePadding - gap - width;
		return SKRect.Create(left, top, gap + width, height);
	}

	internal IslandGlassSurfaceSet.WindowShape GetWindowShape() => _glassSurfaces.CurrentShape;

	private SKRect GetUnscaledIslandBounds(CardPanelController controller, float stageWidth)
	{
		float width = controller.Width * controller.PulseScale;
		float height = controller.Height * controller.PulseScale;
		float gap = controller.IsNotchShape && controller.TopOffset < 1f ? 0f : controller.TopOffset;
		float companionShift = controller.CompanionSeparation / 2f;
		if (!IsSideDocked()) return SKRect.Create((stageWidth - width) / 2f - companionShift, Side == IslandSide.Bottom ? StageHeight - gap - height : gap, width, height);
		// The canvas zooms around the side's midpoint. Clamp the visible height, then undo the zoom for layout.
		float scaledHeight = height * GetCardScale(controller);
		float top = IslandEdgeGeometry.ClampPosition(SideCenterY, scaledHeight + controller.CompanionSeparation, StageHeight, _metrics.SideMargin)
			+ (scaledHeight - height) / 2f;
		float left = Side == IslandSide.Left ? StagePadding + gap : stageWidth - StagePadding - gap - width;
		return SKRect.Create(left, top, width, height);
	}

	private SKRect GetCompanionLayout(SKRect primary, CardPanelController controller)
	{
		float distance = controller.CompanionSeparation;
		if (distance <= 0f) return default;
		bool side = IsSideDocked();
		float thickness = MathF.Min(controller.CompanionDiameter, side ? primary.Width : primary.Height);
		float span = MathF.Min(controller.CompactSpan, side ? primary.Height : primary.Width);
		float along = (span - controller.CompanionDiameter) / 2f + distance;
		float x = !side ? primary.MidX + along : Side == IslandSide.Left ? primary.Left + thickness / 2f : primary.Right - thickness / 2f;
		float y = side ? primary.MidY + along : Side == IslandSide.Bottom ? primary.Bottom - thickness / 2f : primary.Top + thickness / 2f;
		float size = thickness * (0.6f + 0.4f * distance / controller.CompanionTravel);
		return SKRect.Create(x - size / 2f, y - size / 2f, size, size);
	}

	public SKRect GetCompanionBounds(CardPanelController controller, float stageWidth)
	{
		if (controller.Mode != IslandMode.Compact || controller.CompanionActivity == Glimbar.Core.Activities.IslandActivity.None)
			return default;
		return GetCompanionLayout(GetUnscaledIslandBounds(controller, stageWidth), controller);
	}

	public bool TryGetCompanionWindowShape(out SKRect bounds, out float radius, out float opacity)
	{
		bounds = _painters.Companion.VisualBounds;
		opacity = _painters.Companion.VisualOpacity;
		bool visible = bounds.Width > 1f && bounds.Height > 1f && opacity > 0.01f;
		if (visible)
			bounds = ScaleRectAbout(bounds, _zoomOrigin, _zoomScale);
		radius = MathF.Min(bounds.Width, bounds.Height) / 2f;
		return visible;
	}

	private float ScaleByPanelFactor(float radius) => radius * _cornerRoundness;

	private bool IsPathTooThin(SKRect bounds)
	{
		return (IsSideDocked() ? bounds.Width : bounds.Height) < 0.75f;
	}

	private float GetNotchFlare(CardPanelController controller)
	{
		if (!controller.IsNotchShape)
		{
			return 0f;
		}
		float flareAmount = 1f - Math.Clamp(controller.TopOffset / MathF.Max(1f, controller.TopGap), 0f, 1f);
		float closed = controller.CompactMetrics.NotchFlare;
		return (closed + (_metrics.NotchFlare - closed) * controller.Expansion) * flareAmount;
	}

}
