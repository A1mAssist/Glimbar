using System;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static PetSprites GetPetSprites(PetKind kind)
	{
		return kind switch
		{
			PetKind.Dog => DogSprites,
			PetKind.Bunny => BunnySprites,
			_ => CatSprites,
		};
	}

	private void DrawIdlePet(SKCanvas canvas, SKRect bounds, IdleShow show, float opacity)
	{
		const float spriteWidth = 28f;
		float endRadius = bounds.Height / 2f;
		float walkDistance = Math.Max(0f, bounds.Width - endRadius * 2f - spriteWidth);
		float left = bounds.Left + endRadius + walkDistance * show.Pose.X;
		DrawPetSprite(canvas, left, bounds.Bottom - 5f, show.Pet, show.Pose, opacity);
	}

	private void DrawSideIdlePet(SKCanvas canvas, SKRect bounds, IdleShow show, float opacity)
	{
		PetPose pose = show.Pose;
		pose.FacingRight = Side == IslandSide.Left;
		if (pose.Action == PetAction.Walk) pose.Action = PetAction.Sit;
		DrawPetSprite(canvas, bounds.MidX - 14f, bounds.MidY + 10f, show.Pet, pose, opacity);
	}

	private void DrawPetSprite(SKCanvas canvas, float left, float bottom, PetKind kind, PetPose pose, float opacity)
	{
		PetSprites sprites = GetPetSprites(kind);
		int hopHeight = 0;
		string[] frame = pose.Action switch
		{
			PetAction.Walk when kind == PetKind.Bunny => GetBunnyHopFrame(sprites, pose.Visual, out hopHeight),
			PetAction.Walk => pose.Visual % 2 == 0 ? sprites.StepA : sprites.StepB,
			PetAction.Sleep => sprites.Sleep,
			_ => pose.Visual == 1 ? sprites.Blink : sprites.Sit,
		};
		float scaleX = canvas.TotalMatrix.ScaleX;
		float pixelSize = MathF.Max(1f, MathF.Round(2f * scaleX)) / scaleX;
		float snappedLeft = MathF.Round(left * scaleX) / scaleX;
		float snappedTop = MathF.Round((bottom - (10 + hopHeight) * pixelSize) * scaleX) / scaleX;
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		bool isAntialias = _fillPaint.IsAntialias;
		_fillPaint.IsAntialias = false;
		try
		{
			for (int row = 0; row < 10; row++)
			{
				string pixels = frame[row];
				for (int column = 0; column < 14; column++)
				{
					if (pixels[pose.FacingRight ? column : (13 - column)] == '#')
					{
						canvas.DrawRect(snappedLeft + column * pixelSize, snappedTop + row * pixelSize, pixelSize, pixelSize, _fillPaint);
					}
				}
			}
			if (pose.Action == PetAction.Sleep)
			{
				DrawPetSleepMarks(canvas, snappedLeft, snappedTop, pixelSize, pose, opacity);
			}
		}
		finally
		{
			_fillPaint.IsAntialias = isAntialias;
		}
	}

	private static string[] GetBunnyHopFrame(PetSprites sprites, int visual, out int hopHeight)
	{
		hopHeight = PetFrameOrder[visual % PetFrameOrder.Length];
		return hopHeight <= 0 ? sprites.StepA : sprites.StepB;
	}

	private void DrawPetSleepMarks(SKCanvas canvas, float left, float top, float pixelSize, PetPose pose, float opacity)
	{
		int eyeColumn = pose.FacingRight ? 12 : 1;
		float originX = left + eyeColumn * pixelSize;
		float unit = pixelSize * 0.5f;
		for (int mark = 0; mark < 2; mark++)
		{
			int phase = (pose.Visual + mark * 2) % 3;
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((208 - phase * 64) * opacity));
			float x = originX + ((pose.FacingRight ? 1 : -1) * (mark * 3 + phase)) * unit;
			float y = top + 2f * pixelSize - phase * pixelSize - (mark * 3) * unit;
			canvas.DrawRect(x, y, unit * 3f, unit, _fillPaint);
			canvas.DrawRect(x + unit, y + unit, unit, unit, _fillPaint);
			canvas.DrawRect(x, y + unit * 2f, unit * 3f, unit, _fillPaint);
		}
	}
}
