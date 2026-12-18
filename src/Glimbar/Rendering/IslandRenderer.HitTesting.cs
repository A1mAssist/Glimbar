using System;
using System.Collections.Generic;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public Hit HitTest(float x, float y)
	{
		SKPoint point = ToPanelPoint(x, y);
		bool insideIsland = _hitIslandUsesPath
			? _islandPath != null && _islandPath.Contains(point.X, point.Y)
			: IsPointInRoundedRect(point, _hitIslandBounds, _hitIslandRadius);
		bool insideCompanion = IsPointInCompanion(point);
		if (!insideIsland && !insideCompanion) return Hit.None;
		if (insideCompanion && !insideIsland) return new Hit(IslandHit.Companion, 0);
		Hit fallback = Hit.None;
		// Later draws are on top. The body is only clickable through empty space.
		for (int i = _hitRegions.Count - 1; i >= 0; i--)
		{
			var (hit, rect) = _hitRegions[i];
			if (!rect.Contains(point)) continue;
			if (hit.Kind != IslandHit.Body) return hit;
			fallback = hit;
		}
		return fallback;
	}

	private static bool IsPointInRoundedRect(SKPoint point, SKRect bounds, float radius)
	{
		if (bounds.IsEmpty || !bounds.Contains(point)) return false;
		float r = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) * 0.5f);
		if (r <= 0.01f) return true;
		float dx = 0f;
		float dy = 0f;
		if (point.X < bounds.Left + r) dx = bounds.Left + r - point.X;
		else if (point.X > bounds.Right - r) dx = point.X - (bounds.Right - r);
		if (point.Y < bounds.Top + r) dy = bounds.Top + r - point.Y;
		else if (point.Y > bounds.Bottom - r) dy = point.Y - (bounds.Bottom - r);
		return dx * dx + dy * dy <= r * r;
	}

	public double GetSeekFraction(float x)
	{
		float panelX = ToPanelPoint(x, 0f).X;
		foreach (var (hit, rect) in _hitRegions)
			if (hit.Kind == IslandHit.Progress && rect.Width > 0)
				return Math.Clamp((panelX - rect.Left) / rect.Width, 0f, 1f);
		return -1;
	}

	private void RegisterHit(IslandHit kind, SKRect bounds, int index = 0) =>
		_hitRegions.Add((new Hit(kind, index), bounds));

	private void ClipHitRegions(int first, SKRect clip)
	{
		for (int index = first; index < _hitRegions.Count; index++)
		{
			var (hit, rect) = _hitRegions[index];
			_hitRegions[index] = (hit, SKRect.Intersect(rect, clip));
		}
	}

	public float GetSliderValue(IslandHit kind, float x, float y)
	{
		SKPoint point = ToPanelPoint(x, y);
		foreach (var (hit, bounds) in _hitRegions)
		{
			if (hit.Kind == kind) return SliderFraction(kind, bounds, point);
		}
		return -1f;
	}

	internal static float SliderFraction(IslandHit kind, SKRect bounds, SKPoint point)
	{
		if (VerticalSliders.Contains(kind))
			return bounds.Height > 0 ? Math.Clamp(1f - (point.Y - bounds.Top) / bounds.Height, 0f, 1f) : -1f;
		float inset = kind == IslandHit.NightLightStrength ? 0f : 7f;
		float width = bounds.Width - 2 * inset;
		return width > 0 ? Math.Clamp((point.X - (bounds.Left + inset)) / width, 0f, 1f) : -1f;
	}

	private SKPoint ToPanelPoint(float x, float y) => _zoomScale == 1f ? new SKPoint(x, y) :
		new SKPoint(_zoomOrigin.X + (x - _zoomOrigin.X) / _zoomScale, _zoomOrigin.Y + (y - _zoomOrigin.Y) / _zoomScale);
	internal float ToPanelDistance(float distance) => distance / _zoomScale;

	private SKPoint? GetPanelPointer() => Pointer is { } point ? ToPanelPoint(point.X, point.Y) : null;

	private static bool IsPointInRect(SKPoint? pointer, SKRect bounds) => pointer is { } point && bounds.Contains(point);

	private bool IsPressedHit(IslandHit kind, SKPoint? pointer, SKRect bounds, int index = 0) =>
		PressedHit.Kind == kind && PressedHit.Index == index && IsPointInRect(pointer, bounds);

	private float GetHitAlpha(IslandHit kind, bool hovered, int index = 0) =>
		SmoothHitValue(_hoverAmounts, (kind, index), hovered, 12f);

	private float GetHitScale(IslandHit kind, bool pressed, int index = 0) =>
		SmoothHitValue(_pressAmounts, (kind, index), pressed, 22f);

	private float SmoothHitValue(Dictionary<(IslandHit, int), float> amounts, (IslandHit, int) key, bool active, float rate)
	{
		float target = active ? 1f : 0f;
		if (_renderingWidget) return target;
		float current = amounts.GetValueOrDefault(key);
		if (current == target) return target;
		float value = EaseValueTowardsTarget(current, target, rate, _frameDeltaSeconds);
		if (IsAnimationPending(value, target)) NeedsRedraw = true;
		else value = target;
		return amounts[key] = value;
	}

	public void StartPressBounce(IslandHit kind) => _hitAnimationTimes[kind] = _animationClock;

	private float GetPressBounce(IslandHit kind)
	{
		if (ReduceMotion || !_hitAnimationTimes.TryGetValue(kind, out double startedAt)) return 0f;
		float elapsed = (float)(_animationClock - startedAt);
		if (elapsed is < 0f or > 0.45f) return 0f;
		NeedsRedraw = true;
		if (elapsed < 0.06f) return elapsed / 0.06f;
		float decay = elapsed - 0.06f;
		return MathF.Exp(-decay / 0.09f) * MathF.Cos(decay * 18f);
	}
}
