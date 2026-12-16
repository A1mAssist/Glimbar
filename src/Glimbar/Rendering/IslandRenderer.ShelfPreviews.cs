using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawShelfImagePreview(SKCanvas canvas, SKRect bounds, SKImage image, float opacity, float hover)
	{
		SKRect previewBounds = SKRect.Inflate(bounds, -1f, -1f);
		DrawCardShadow(canvas, previewBounds, 9f, opacity, hover);
		using var preview = BuildRoundedRectPath(previewBounds, ScaleByPanelFactor(9f), 0f);
		FillPathWithImage(canvas, preview, image, previewBounds, opacity);
		DrawRoundedOutline(canvas, previewBounds, 9f, opacity);
	}

	private static void FillPathWithImage(SKCanvas canvas, SKPath path, SKImage image, SKRect bounds, float opacity)
	{
		SKRect imageBounds = GetAspectFillRect(image, bounds);
		SKMatrix localMatrix = SKMatrix.CreateScaleTranslation(imageBounds.Width / (float)image.Width, imageBounds.Height / (float)image.Height, imageBounds.Left, imageBounds.Top);
		using SKShader shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, _mipmapSampling, localMatrix);
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true,
			Shader = shader,
			Color = SKColors.White.WithAlpha((byte)(255f * opacity))
		};
		canvas.DrawPath(path, paint);
	}

	private void DrawShelfVideoPreview(SKCanvas canvas, SKRect bounds, SKImage? image, float opacity, float hover)
	{
		SKRect previewBounds = SKRect.Inflate(bounds, -1f, -1f);
		DrawCardShadow(canvas, previewBounds, 9f, opacity, hover);
		using (var preview = BuildRoundedRectPath(previewBounds, ScaleByPanelFactor(9f), 0f))
		{
			if (image != null)
			{
				FillPathWithImage(canvas, preview, image, previewBounds, opacity);
			}
			else
			{
				using SKShader shader = SKShader.CreateLinearGradient(new SKPoint(previewBounds.Left, previewBounds.Top), new SKPoint(previewBounds.Right, previewBounds.Bottom), new SKColor[2]
				{
					new SKColor(94, 92, 230).WithAlpha((byte)(255f * opacity)),
					new SKColor(10, 132, byte.MaxValue).WithAlpha((byte)(255f * opacity))
				}, SKShaderTileMode.Clamp);
				_fillPaint.Color = SKColors.White;
				_fillPaint.Shader = shader;
				canvas.DrawPath(preview, _fillPaint);
				_fillPaint.Shader = null;
			}
		}
		DrawRoundedOutline(canvas, previewBounds, 9f, opacity);
		SKPoint playCenter = new SKPoint(previewBounds.Left + 11f, previewBounds.Bottom - 11f);
		_fillPaint.Color = SKColors.Black.WithAlpha((byte)(153f * opacity));
		canvas.DrawCircle(playCenter, 8f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Play, playCenter.X + 0.8f, playCenter.Y, 8f, SKColors.White.WithAlpha((byte)(255f * opacity)), true);
	}

	private void DrawShelfAudioPreview(SKCanvas canvas, SKRect bounds, ShelfItem audio, float opacity, float hover)
	{
		float discRadius = bounds.Width / 2f - 4f;
		SKPoint center = new SKPoint(bounds.MidX, bounds.MidY);
		DrawCardShadow(canvas, SKRect.Create(center.X - discRadius, center.Y - discRadius, discRadius * 2f, discRadius * 2f), discRadius, opacity, hover);
		_fillPaint.Color = new SKColor(16, 16, 18).WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(center, discRadius, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 0.8f;
		_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(28f * opacity));
		for (int grooveIndex = 1; grooveIndex <= 4; grooveIndex++)
		{
			canvas.DrawCircle(center, discRadius - 3f - (float)grooveIndex * 3.2f, _hairlineStrokePaint);
		}
		using (SKShader shader = SKShader.CreateSweepGradient(center, new SKColor[5]
		{
			SKColors.Transparent,
			GetContrastColor().WithAlpha((byte)(48f * opacity)),
			SKColors.Transparent,
			GetContrastColor().WithAlpha((byte)(32f * opacity)),
			SKColors.Transparent
		}, new float[5] { 0f, 0.15f, 0.3f, 0.65f, 0.8f }))
		{
			_fillPaint.Color = SKColors.White;
			_fillPaint.Shader = shader;
			canvas.DrawCircle(center, discRadius - 2f, _fillPaint);
			_fillPaint.Shader = null;
		}
		SKColor labelColor = GetFileTypeGradient(audio).From;
		_fillPaint.Color = labelColor.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(center, discRadius * 0.36f, _fillPaint);
		_fillPaint.Color = SKColors.Black.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(center, 1.8f, _fillPaint);
	}

	private void DrawShelfFolderPreview(SKCanvas canvas, SKRect bounds, float opacity, float hover)
	{
		SKRect folderBounds = new SKRect(bounds.Left + 2f, bounds.Top + 12f, bounds.Right - 2f, bounds.Bottom - 6f);
		DrawCardShadow(canvas, folderBounds, 7f, opacity, hover);
		using (var builder = new SKPathBuilder())
		{
			builder.AddRoundRect(new SKRect(folderBounds.Left, folderBounds.Top - 6f, folderBounds.Left + 26f, folderBounds.Top + 10f), 4f, 4f);
			builder.AddRoundRect(new SKRect(folderBounds.Left, folderBounds.Top - 1f, folderBounds.Right, folderBounds.Bottom), 7f, 7f);
			using var folder = builder.Detach();
			_fillPaint.Color = new SKColor(232, 152, 26).WithAlpha((byte)(255f * opacity));
			canvas.DrawPath(folder, _fillPaint);
		}
		SKRect frontBounds = new SKRect(folderBounds.Left, folderBounds.Top + 7f, folderBounds.Right, folderBounds.Bottom);
		using SKShader shader = SKShader.CreateLinearGradient(new SKPoint(0f, frontBounds.Top), new SKPoint(0f, frontBounds.Bottom), new SKColor[2]
		{
			new SKColor(byte.MaxValue, 208, 92).WithAlpha((byte)(255f * opacity)),
			new SKColor(byte.MaxValue, 176, 46).WithAlpha((byte)(255f * opacity))
		}, SKShaderTileMode.Clamp);
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = shader;
		canvas.DrawRoundRect(new SKRoundRect(frontBounds, 7f), _fillPaint);
		_fillPaint.Shader = null;
	}

	private void DrawShelfDocumentPreview(SKCanvas canvas, SKRect bounds, ShelfItem shelfItem, SKImage? page, float opacity, float hover)
	{
		SKRect pageBounds = new SKRect(bounds.Left + 7f, bounds.Top, bounds.Right - 7f, bounds.Bottom);
		using var builder = new SKPathBuilder();
		builder.MoveTo(pageBounds.Left + 4f, pageBounds.Top);
		builder.LineTo(pageBounds.Right - 12f, pageBounds.Top);
		builder.LineTo(pageBounds.Right, pageBounds.Top + 12f);
		builder.LineTo(pageBounds.Right, pageBounds.Bottom - 4f);
		builder.QuadTo(pageBounds.Right, pageBounds.Bottom, pageBounds.Right - 4f, pageBounds.Bottom);
		builder.LineTo(pageBounds.Left + 4f, pageBounds.Bottom);
		builder.QuadTo(pageBounds.Left, pageBounds.Bottom, pageBounds.Left, pageBounds.Bottom - 4f);
		builder.LineTo(pageBounds.Left, pageBounds.Top + 4f);
		builder.QuadTo(pageBounds.Left, pageBounds.Top, pageBounds.Left + 4f, pageBounds.Top);
		builder.Close();
		using var document = builder.Detach();
		DrawCardShadow(canvas, pageBounds, 4f, opacity, hover);
		SKColor fileColor = GetFileTypeGradient(shelfItem).From;
		if (page != null)
		{
			FillPathWithImage(canvas, document, page, pageBounds, opacity);
		}
		else
		{
			_fillPaint.Color = new SKColor(242, 240, 234).WithAlpha((byte)(255f * opacity));
			canvas.DrawPath(document, _fillPaint);
			_fillPaint.Color = fileColor.WithAlpha((byte)(56f * opacity));
			canvas.DrawPath(document, _fillPaint);
			_fillPaint.Color = SKColors.Black.WithAlpha((byte)(34f * opacity));
			for (int lineIndex = 0; lineIndex < 3; lineIndex++)
			{
				canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(pageBounds.Left + 6f, pageBounds.Top + 9f + (float)lineIndex * 6f, ((lineIndex == 2) ? 0.55f : 0.8f) * (pageBounds.Width - 12f), 2.5f), 1.2f), _fillPaint);
			}
		}
		builder.MoveTo(pageBounds.Right - 12f, pageBounds.Top);
		builder.LineTo(pageBounds.Right - 12f, pageBounds.Top + 12f - 2f);
		builder.QuadTo(pageBounds.Right - 12f, pageBounds.Top + 12f, pageBounds.Right - 12f + 2f, pageBounds.Top + 12f);
		builder.LineTo(pageBounds.Right, pageBounds.Top + 12f);
		builder.Close();
		using var fold = builder.Detach();
		_fillPaint.Color = BlendColor(fileColor, SKColors.White, 0.35f).WithAlpha((byte)(255f * opacity));
		canvas.DrawPath(fold, _fillPaint);
		string extension = shelfItem.Extension.ToUpperInvariant();
		if (extension.Length > 4)
		{
			extension = extension.Substring(0, 4);
		}
		if (extension.Length > 0)
		{
			SKRect badgeBounds = SKRect.Create(pageBounds.Left + 4f, pageBounds.Bottom - 20f, pageBounds.Width - 8f, 14f);
			_fillPaint.Color = fileColor.WithAlpha((byte)(255f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(badgeBounds, 4f), _fillPaint);
			_textPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
			DrawText(canvas, extension, badgeBounds.MidX, badgeBounds.Bottom - 3.5f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		}
	}
}
