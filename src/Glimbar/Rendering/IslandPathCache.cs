using System;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class IslandPathCache : IDisposable
{
	private SKPath? _islandPath;
	private SKPath? _innerEdgePath;
	private SKRoundRect? _occlusionClip;
	private (SKRect Rect, float Radius, float Flare, IslandSide Side) _islandPathKey;
	private (SKRect Rect, float Radius, float Flare, IslandSide Side) _innerEdgePathKey;
	private SKRect _hitBounds;
	private float _hitRadius;
	private bool _hitUsesPath;

	public RoundedClipMask Mask { get; } = new();

	public SKPath? UpdateIslandShape(SKRect bounds, float radius, float flare, IslandSide side)
	{
		SKPath? path = flare > 0.01f
			? GetOrCreate(ref _islandPath, ref _islandPathKey, bounds, radius, flare, side)
			: null;
		_hitBounds = bounds;
		_hitRadius = radius;
		_hitUsesPath = path is not null;
		return path;
	}

	public void ClearIslandShape()
	{
		_hitBounds = default;
		_hitUsesPath = false;
	}

	public bool Contains(float x, float y)
	{
		return _hitUsesPath
			? _islandPath != null && _islandPath.Contains(x, y)
			: IsPointInRoundedRect(new SKPoint(x, y), _hitBounds, _hitRadius);
	}

	public bool ClipOutsideIsland(SKCanvas canvas, SKRect circle)
	{
		if (!_hitUsesPath && !_hitBounds.IntersectsWith(circle)) return true;
		// A circle is covered exactly when its center lies inside the inset silhouette.
		float radius = circle.Width / 2f;
		if (IsPointInRoundedRect(new SKPoint(circle.MidX, circle.MidY),
			SKRect.Inflate(_hitBounds, -radius, -radius), MathF.Max(0f, _hitRadius - radius)))
			return false;
		if (_hitUsesPath)
			canvas.ClipPath(_islandPath!, SKClipOperation.Difference, antialias: true);
		else
		{
			_occlusionClip ??= new SKRoundRect();
			_occlusionClip.SetRect(_hitBounds, _hitRadius, _hitRadius);
			canvas.ClipRoundRect(_occlusionClip, SKClipOperation.Difference, antialias: true);
		}
		return true;
	}

	public SKPath? GetInnerEdgePath(SKRect bounds, float radius, float flare, IslandSide side)
	{
		return flare > 0.01f
			? GetOrCreate(ref _innerEdgePath, ref _innerEdgePathKey, bounds, radius, flare, side)
			: null;
	}

	public void Dispose()
	{
		Mask.Dispose();
		_occlusionClip?.Dispose();
		_islandPath?.Dispose();
		_islandPath = null;
		_innerEdgePath?.Dispose();
		_innerEdgePath = null;
	}

	private static SKPath GetOrCreate(ref SKPath? path,
		ref (SKRect Rect, float Radius, float Flare, IslandSide Side) madeFor,
		SKRect bounds, float radius, float flare, IslandSide side)
	{
		if (path != null && madeFor == (bounds, radius, flare, side))
			return path;
		SKPath updated = BuildIslandPath(bounds, radius, flare, side);
		path?.Dispose();
		path = updated;
		madeFor = (bounds, radius, flare, side);
		return path;
	}

	private static SKPath BuildIslandPath(SKRect bounds, float radius, float flare, IslandSide side)
	{
		if (side == IslandSide.Top)
			return BuildRoundedRectPath(bounds, radius, flare);
		if (side == IslandSide.Bottom)
		{
			SKPath bottomPath = BuildRoundedRectPath(SKRect.Create(0f, 0f, bounds.Width, bounds.Height), radius, flare);
			SKMatrix mirror = new(1f, 0f, bounds.Left, 0f, -1f, bounds.Bottom, 0f, 0f, 1f);
			bottomPath.Transform(in mirror);
			return bottomPath;
		}
		SKPath path = BuildRoundedRectPath(SKRect.Create(0f, 0f, bounds.Height, bounds.Width), radius, flare);
		SKMatrix transform = side == IslandSide.Left
			? new SKMatrix(0f, 1f, bounds.Left, 1f, 0f, bounds.Top, 0f, 0f, 1f)
			: new SKMatrix(0f, -1f, bounds.Right, 1f, 0f, bounds.Top, 0f, 0f, 1f);
		path.Transform(in transform);
		return path;
	}

	private static SKPath BuildRoundedRectPath(SKRect bounds, float radius, float flare)
	{
		using SKPathBuilder path = new();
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

	private static bool IsPointInRoundedRect(SKPoint point, SKRect bounds, float radius)
	{
		if (bounds.IsEmpty || !bounds.Contains(point))
			return false;
		float r = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) * 0.5f);
		if (r <= 0.01f)
			return true;
		float dx = 0f;
		float dy = 0f;
		if (point.X < bounds.Left + r)
			dx = bounds.Left + r - point.X;
		else if (point.X > bounds.Right - r)
			dx = point.X - (bounds.Right - r);
		if (point.Y < bounds.Top + r)
			dy = bounds.Top + r - point.Y;
		else if (point.Y > bounds.Bottom - r)
			dy = point.Y - (bounds.Bottom - r);
		return dx * dx + dy * dy <= r * r;
	}
}
