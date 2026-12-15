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

	private bool IsSideDocked()
	{
		return Side != IslandSide.Top;
	}

	private SKPoint GetZoomOrigin(SKRect bounds, float stageWidth)
	{
		return Side switch
		{
			IslandSide.Left => new SKPoint(bounds.Left, bounds.MidY),
			IslandSide.Right => new SKPoint(bounds.Right, bounds.MidY),
			_ => new SKPoint(stageWidth / 2f, bounds.Top),
		};
	}

	private SKRect GetPanelRect(SKRect bounds, CardPanelController controller)
	{
		// Reveal the panel through the animated island without reflowing controls on every frame.
		SpringVector size = controller.PanelLayoutSize;
		return Side switch
		{
			IslandSide.Left => SKRect.Create(bounds.Left, bounds.MidY - size.Y / 2f, size.X, size.Y),
			IslandSide.Right => SKRect.Create(bounds.Right - size.X, bounds.MidY - size.Y / 2f, size.X, size.Y),
			_ => SKRect.Create(bounds.MidX - size.X / 2f, bounds.Top, size.X, size.Y),
		};
	}

	public SKRect GetIslandBounds(CardPanelController controller, float stageWidth)
	{
		SKRect bounds = GetUnscaledIslandBounds(controller, stageWidth);
		float scale = GetCardScale(controller);
		if (scale == 1f) return bounds;
		SKPoint origin = GetZoomOrigin(bounds, stageWidth);
		float Zoom(float value, float center) => center + (value - center) * scale;
		return new SKRect(Zoom(bounds.Left, origin.X), Zoom(bounds.Top, origin.Y),
			Zoom(bounds.Right, origin.X), Zoom(bounds.Bottom, origin.Y));
	}

	public SKRect GetCompactBounds(float width, float height, float gap, float stageWidth)
	{
		if (!IsSideDocked()) return SKRect.Create((stageWidth - width) / 2f, 0f, width, gap + height);
		float top = IslandEdgeGeometry.ClampPosition(SideCenterY, height, StageHeight, _metrics.SideMargin);
		float left = Side == IslandSide.Left ? StagePadding : stageWidth - StagePadding - gap - width;
		return SKRect.Create(left, top, gap + width, height);
	}

	public (SKRect Rect, float Radius, bool Notch, bool Visible) GetWindowShape(CardPanelController model, float stageWidth)
	{
		SKRect bounds = GetIslandBounds(model, stageWidth);
		bool visible = model.Mode != IslandMode.Hidden || !IsPathTooThin(bounds);
		float radius = MathF.Min(model.CornerRadius * GetCardScale(model), MathF.Min(bounds.Width, bounds.Height) / 2f);
		return (bounds, radius, GetNotchFlare(model) > 0.01f, visible);
	}

	private SKRect GetUnscaledIslandBounds(CardPanelController controller, float stageWidth)
	{
		float width = controller.Width * controller.PulseScale;
		float height = controller.Height * controller.PulseScale;
		float gap = controller.IsNotchShape && controller.TopOffset < 1f ? 0f : controller.TopOffset;
		if (!IsSideDocked()) return SKRect.Create((stageWidth - width) / 2f, gap, width, height);
		// The canvas zooms around the side's midpoint. Clamp the visible height, then undo the zoom for layout.
		float scaledHeight = height * GetCardScale(controller);
		float top = IslandEdgeGeometry.ClampPosition(SideCenterY, scaledHeight, StageHeight, _metrics.SideMargin)
			+ (scaledHeight - height) / 2f;
		float left = Side == IslandSide.Left ? StagePadding + gap : stageWidth - StagePadding - gap - width;
		return SKRect.Create(left, top, width, height);
	}

	private float ScaleByPanelFactor(float radius) => radius * _cornerRoundness;

	private static SKPath GetOrCreateIslandPath(ref SKPath? path,
		ref (SKRect Rect, float Radius, float Flare, IslandSide Side) madeFor,
		SKRect bounds, float radius, float flare, IslandSide side)
	{
		if (path != null && madeFor == (bounds, radius, flare, side)) return path;
		var updated = BuildIslandPath(bounds, radius, flare, side);
		path?.Dispose();
		path = updated;
		madeFor = (bounds, radius, flare, side);
		return path;
	}

	private bool IsPathTooThin(SKRect bounds)
	{
		return (IsSideDocked() ? bounds.Width : bounds.Height) < 0.75f;
	}

	private static SKPath BuildIslandPath(SKRect bounds, float radius, float flare, IslandSide side)
	{
		if (side == IslandSide.Top || flare <= 0.01f)
		{
			return BuildRoundedRectPath(bounds, radius, flare);
		}
		SKPath path = BuildRoundedRectPath(SKRect.Create(0f, 0f, bounds.Height, bounds.Width), radius, flare);
		SKMatrix transform = (side == IslandSide.Left) ? new SKMatrix(0f, 1f, bounds.Left, 1f, 0f, bounds.Top, 0f, 0f, 1f) : new SKMatrix(0f, -1f, bounds.Right, 1f, 0f, bounds.Top, 0f, 0f, 1f);
		path.Transform(in transform);
		return path;
	}

	private float GetNotchFlare(CardPanelController controller)
	{
		if (!controller.IsNotchShape)
		{
			return 0f;
		}
		float flareAmount = 1f - Math.Clamp(controller.TopOffset / MathF.Max(1f, controller.TopGap), 0f, 1f);
		return _metrics.NotchFlare * flareAmount;
	}

	private static SKPath BuildRoundedRectPath(SKRect bounds, float radius, float flare)
	{
		using var path = new SKPathBuilder();
		if (flare <= 0.01f)
		{
			path.AddRoundRect(bounds, radius, radius);
			return path.Detach();
		}
		float left = bounds.Left;
		float top = bounds.Top;
		float right = bounds.Right;
		float bottom = bounds.Bottom;
		float cornerRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		float flareRadius = MathF.Min(flare, bounds.Height / 2f);
		float flareDiameter = 2f * flareRadius;
		float cornerDiameter = 2f * cornerRadius;
		path.MoveTo(left - flareRadius, top - 4f);
		path.LineTo(left - flareRadius, top);
		path.ArcTo(new SKRect(left - flareDiameter, top, left, top + flareDiameter), -90f, 90f, forceMoveTo: false);
		path.LineTo(left, bottom - cornerRadius);
		path.ArcTo(new SKRect(left, bottom - cornerDiameter, left + cornerDiameter, bottom), 180f, -90f, forceMoveTo: false);
		path.LineTo(right - cornerRadius, bottom);
		path.ArcTo(new SKRect(right - cornerDiameter, bottom - cornerDiameter, right, bottom), 90f, -90f, forceMoveTo: false);
		path.LineTo(right, top + flareRadius);
		path.ArcTo(new SKRect(right, top, right + flareDiameter, top + flareDiameter), 180f, 90f, forceMoveTo: false);
		path.LineTo(right + flareRadius, top - 4f);
		path.Close();
		return path.Detach();
	}
}
