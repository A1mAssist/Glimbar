using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private const float PetSpriteWidth = 32f;
	private const int PetMaskColumns = 16;
	private const int PetMaskRows = 12;
	private const float PetMinWalkSpace = 44f;
	private const float PetCaptionGap = 8f;
	private const float PetCaptionInset = 14f;
	private const float PetCaptionMaxWidth = 120f;
	private const float PetHitInflateX = 4f;
	private const float PetHitInflateY = 3f;

	private float _petCenterX;
	private readonly Dictionary<PetSpritePathKey, SKPath[]> _petSpritePaths = new();

	private readonly record struct PetSpritePathKey(PetKind Kind, PetClip Clip, int FrameIndex, bool FacingRight);

	public bool PetHitAvailable => _hitRegions.Exists(entry => entry.Hit.Kind == IslandHit.Pet);

	public int GetPetPointerDirection(float x, float y)
	{
		if (!PetHitAvailable) return 0;
		SKPoint point = ToPanelPoint(x, y);
		return point.X < _petCenterX ? -1 : 1;
	}

	private void DrawIdlePet(SKCanvas canvas, SKRect bounds, IdleShow show, float opacity)
	{
		float endRadius = bounds.Height / 2f;
		float walkDistance = Math.Max(0f, bounds.Width - endRadius * 2f - PetSpriteWidth);
		string caption = PetCatalog.NormalizeName(show.PetName);
		float captionWidth = 0f;
		if (caption.Length > 0)
		{
			// Reserve a right-aligned name area without taking away the sprite's walking room.
			float available = MathF.Min(PetCaptionMaxWidth, MathF.Max(0f, walkDistance - PetCaptionGap - PetMinWalkSpace));
			captionWidth = MathF.Min(available, MeasureTextWidth(_captionFont, caption));
			if (captionWidth > 0f)
			{
				walkDistance = Math.Max(0f, walkDistance - captionWidth - PetCaptionGap);
			}
			else
			{
				caption = "";
			}
		}
		float left = bounds.Left + endRadius + walkDistance * show.Pose.X;
		DrawPetSprite(canvas, bounds, left, bounds.Bottom - 5f, show, show.Pose, opacity);
		if (caption.Length > 0 && opacity > 0.001f)
		{
			string label = EllipsizeText(caption, _captionFont, captionWidth);
			_textPaint.Color = GetMutedTextColor(204, opacity);
			DrawText(canvas, label, bounds.Right - PetCaptionInset, bounds.MidY + 4.5f, SKTextAlign.Right, _captionFont, _textPaint);
		}
	}

	private void DrawSideIdlePet(SKCanvas canvas, SKRect bounds, IdleShow show, float opacity)
	{
		PetPose pose = show.Pose with { FacingRight = Side == IslandSide.Left };
		if (pose.Clip == PetClip.Walk)
			pose = pose with { Clip = PetClip.Sit, Frame = 0, FrameProgress = 0f };
		DrawPetSprite(canvas, bounds, bounds.MidX - PetSpriteWidth / 2f, bounds.MidY + 10f, show, pose, opacity);
	}

	private void DrawPetSprite(SKCanvas canvas, SKRect bounds, float left, float bottom, IdleShow show, PetPose pose, float opacity)
	{
		PetDefinition definition = PetCatalog.Get(show.Pet);
		PetClip clipKind = ReduceMotion ? PetClip.Sit : pose.Clip;
		PetAnimationClip clip = definition.GetClip(clipKind);
		int frameIndex = ReduceMotion ? 0 : Math.Clamp(pose.Frame, 0, clip.Frames.Count - 1);
		PetFrame frame = clip.Frames[frameIndex];
		bool hovered = pose.Hovered && !ReduceMotion;
		float scaleX = canvas.TotalMatrix.ScaleX;
		float pixelSize = MathF.Max(1f, MathF.Round(2f * scaleX)) / scaleX;
		float hoverLift = hovered ? 1f : 0f;
		float spriteLeft = left + frame.OffsetX * pixelSize;
		float spriteTop = bottom - (PetMaskRows + frame.OffsetY + hoverLift) * pixelSize;
		float snappedLeft = MathF.Round(spriteLeft * scaleX) / scaleX;
		float snappedTop = MathF.Round(spriteTop * scaleX) / scaleX;
		SKRect spriteBounds = new SKRect(snappedLeft, snappedTop, snappedLeft + PetMaskColumns * pixelSize, snappedTop + PetMaskRows * pixelSize);
		_petCenterX = spriteBounds.MidX;
		RegisterHit(IslandHit.Pet, SKRect.Inflate(spriteBounds, PetHitInflateX, PetHitInflateY));

		PetColorPalette palette = PetCatalog.GetColor(show.PetColor);
		SKColor foreground = GetForegroundColor();
		SKColor coatColor = foreground;
		if (palette.Coat is int coat)
			coatColor = AdaptPetPartColor(coat, PetPalettePart.Coat);
		SKColor markColor = palette.Mark is int mark ? AdaptPetPartColor(mark, PetPalettePart.Mark) : coatColor;
		SKColor accentColor = palette.Accent is int accent
			? AdaptPetPartColor(accent, PetPalettePart.Accent)
			: GetInvertedForegroundColor();
		byte alpha = (byte)(240f * opacity);
		SKColor coatFill = coatColor.WithAlpha(alpha);
		SKColor markFill = markColor.WithAlpha(alpha);
		SKColor accentFill = accentColor.WithAlpha(alpha);
		bool isAntialias = _fillPaint.IsAntialias;
		_fillPaint.IsAntialias = false;
		SKPath[] paths = GetPetSpritePaths(show.Pet, clipKind, frameIndex, pose.FacingRight, frame.Rows);
		int saveCount = canvas.Save();
		try
		{
			try
			{
				canvas.Translate(snappedLeft, snappedTop);
				canvas.Scale(pixelSize);
				if (!paths[0].IsEmpty)
				{
					_fillPaint.Color = coatFill;
					canvas.DrawPath(paths[0], _fillPaint);
				}
				if (!paths[1].IsEmpty)
				{
					_fillPaint.Color = markFill;
					canvas.DrawPath(paths[1], _fillPaint);
				}
				if (!paths[2].IsEmpty)
				{
					_fillPaint.Color = accentFill;
					canvas.DrawPath(paths[2], _fillPaint);
				}
			}
			finally
			{
				canvas.RestoreToCount(saveCount);
			}
			if (!ReduceMotion && pose.Effect == PetEffect.Heart)
				DrawPetHearts(canvas, bounds, spriteBounds, pose.FacingRight, pixelSize, pose.EffectProgress, opacity);
			if (hovered)
				DrawPetHoverSparkle(canvas, spriteBounds, pose.FacingRight, pixelSize, pose.FrameProgress, opacity);
			if (ReduceMotion) return;
			if (pose.Clip == PetClip.Sleep)
				DrawPetSleepMarks(canvas, spriteBounds, pixelSize, pose.FacingRight, pose.EffectProgress, opacity);
			if (pose.Effect == PetEffect.AlertMark)
				DrawPetAlertMark(canvas, bounds, spriteBounds, pose.FacingRight, pixelSize, pose.EffectProgress, opacity);
		}
		finally
		{
			_fillPaint.IsAntialias = isAntialias;
		}
	}

	private SKPath[] GetPetSpritePaths(PetKind kind, PetClip clip, int frameIndex, bool facingRight, string[] rows)
	{
		var key = new PetSpritePathKey(kind, clip, frameIndex, facingRight);
		if (_petSpritePaths.TryGetValue(key, out SKPath[]? paths))
		{
			return paths;
		}
		using SKPathBuilder coat = new();
		using SKPathBuilder mark = new();
		using SKPathBuilder accent = new();
		for (int row = 0; row < PetMaskRows && row < rows.Length; row++)
		{
			string pixels = rows[row];
			for (int column = 0; column < PetMaskColumns && column < pixels.Length; column++)
			{
				char pixel = pixels[facingRight ? column : (PetMaskColumns - 1 - column)];
				SKPathBuilder? target = pixel switch
				{
					'.' => null,
					'+' => mark,
					'o' => accent,
					_ => coat
				};
				target?.AddRect(SKRect.Create(column, row, 1f, 1f));
			}
		}
		paths = [coat.Detach(), mark.Detach(), accent.Detach()];
		_petSpritePaths[key] = paths;
		return paths;
	}

	private void DisposePetSpritePaths()
	{
		foreach (SKPath[] paths in _petSpritePaths.Values)
		{
			foreach (SKPath path in paths)
			{
				path.Dispose();
			}
		}
		_petSpritePaths.Clear();
	}
}
