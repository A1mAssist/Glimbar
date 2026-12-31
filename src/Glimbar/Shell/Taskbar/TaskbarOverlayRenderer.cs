using System;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer : IDisposable
{
	public const float GarlandHoverExtensionDip = 16f;
	public const float BarHeightDip = BarHeight;
	public const float HorizontalOverlayExtraDepthDip = 136f;
	public const float CornerRadiusDip = CornerRadius;
	public const float FlareRadiusDip = FlareRadius;
	public const float IslandInsetDip = IslandInset;
	public const float VerticalOverlayExtraDepthDip = 240f;
	public const float TrayOverflowWidthDip = TrayOverflowWidth;

	public bool IsIslandStyle { get; set; }
	public bool UseCpuChroma { get; set; }
	public ThemePalette Theme
	{
		get;
		set
		{
			if (field != value) ResetBackdrop();
			field = value;
		}
	} = ThemePalette.Resolve("black", "white");
	public SKPointI ScreenOrigin { get; set; }
	public IslandSide Edge { get; set; } = IslandSide.Bottom;
	public float BarLength { get; set; }
	public GlassBackdrop? Backdrop { get; set; }
	public bool NativeGlassBackdrop { get; set; }
	internal SKPath? LastOutline { get; private set; }

	private float _renderScale = 1f;
	private readonly SKPaint _iconPaint = new() { IsAntialias = false };
	private readonly SKPaint _fillPaint = new() { IsAntialias = true };
	private readonly SKPaint _strokePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
	private bool _lightSurface;
	private (uint Image, SKRectI Bounds) _wallpaperSample;
	private bool _lightWallpaper;
	private bool _hasChroma;

	private static readonly SKColor AttentionColor = new(255, 159, 10);
	private SKColor ContrastColor => _lightSurface ? SKColors.Black : SKColors.White;
	private SKColor PrimaryColor => _lightSurface ? new SKColor(28, 28, 30) : SKColors.White.WithAlpha(242);
	private SKColor SecondaryColor => _lightSurface
		? new SKColor(28, 28, 30, (byte)(_hasChroma ? 216 : 160))
		: SKColors.White.WithAlpha((byte)(_hasChroma ? 216 : 180));

	public bool CanUseDisplayPixelGeometry() => Theme.Pill.Alpha == byte.MaxValue || (Theme.Glass && (NativeGlassBackdrop || Backdrop is not null));

	private readonly ref struct CanvasState(SKCanvas canvas)
	{
		private readonly int _saveCount = canvas.Save();
		public void Dispose() => canvas.RestoreToCount(_saveCount);
	}

	private SKPaint Fill(SKColor color)
	{
		_fillPaint.Color = color;
		return _fillPaint;
	}

	private bool LightWallpaper(SKCanvas canvas, SKRect bar)
	{
		if (Backdrop is not { } wallpaper) return false;
		var bounds = SKRectI.Round(canvas.TotalMatrix.MapRect(bar));
		bounds.Offset(ScreenOrigin.X, ScreenOrigin.Y);
		var key = (wallpaper.Image.UniqueId, bounds);
		if (_wallpaperSample != key)
		{
			_lightWallpaper = WallpaperGlassService.WithRegionLuminance(wallpaper, bounds).Luminance >= .53f;
			_wallpaperSample = key;
		}
		return _lightWallpaper;
	}

	public void DrawTaskbar(SKCanvas canvas, float dpiScale, float layoutWidth, float layoutHeight,
		TaskbarScene scene, TaskbarArrangement layout, float barWidth, TaskbarPointer pointer, bool clear = true)
	{
		if (clear)
		{
			canvas.Clear(SKColors.Transparent);
		}
		bool transparent = Theme.Name == "transparent";
		_hasChroma = Theme.Chroma is not null;
		using var frame = new CanvasState(canvas);
		canvas.Scale(dpiScale);
		_renderScale = dpiScale;

		// Drag positions keep the unswelled slot layout, while the strip itself can still bulge upward.
		DockSwell? swell = pointer.Dragged < 0 ? pointer.Swell : null;
		DockSwell? backgroundSwell = pointer.Dragged < 0 ? pointer.Swell : pointer.DragSwell;
		SKRect bar = GetBarBounds(layoutWidth, layoutHeight, barWidth + (backgroundSwell?.Extra ?? 0f), dpiScale, IsIslandStyle ? IslandInset : 0f);
		// Keep the contrast stable as the cursor magnifies individual icons.
		_lightSurface = transparent ? LightWallpaper(canvas, GetBarBounds(layoutWidth, layoutHeight, layout.Width,
			dpiScale, IsIslandStyle ? IslandInset : 0f)) : Theme.LightSurface;
		float slotsLeft = GetSlotOriginX(layoutWidth, layout, dpiScale);
		SKPath outline = GetTaskbarPath(bar, backgroundSwell, slotsLeft);
		LastOutline = outline;
		float peakLift = backgroundSwell is null ? 0f : DockLift * backgroundSwell.Peak;
		var raisedBar = new SKRect(bar.Left, bar.Top - peakLift, bar.Right, bar.Bottom);
		bool showGarland = LightGarlandPainter.IsChristmasTheme(Theme);
		bool attentionAnimating = RememberFlashingApps(scene) || AttentionAnimating;
		if (!showGarland && (!attentionAnimating || pointer.Hover < 0) && TryDrawStaticFrame(canvas, dpiScale, layoutWidth, layoutHeight, barWidth, scene, layout,
			pointer, bar, raisedBar, slotsLeft, outline, attentionAnimating))
		{
			if (pointer.Label is { Length: > 0 } staticLabel)
			{
				DrawPointerLabel(canvas, staticLabel, pointer.LabelX, raisedBar.Top, layoutWidth);
			}
			return;
		}
		if (!transparent)
		{
			DrawBackdrop(canvas, outline, raisedBar, bar);
			DrawOutline(canvas, outline, raisedBar, dpiScale);
		}

		if (showGarland)
		{
			DrawSnowDrift(canvas, bar, backgroundSwell, slotsLeft, dpiScale);
		}

		using (new CanvasState(canvas))
		{
			canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
			DrawSlots(canvas, scene, layout, pointer, bar, slotsLeft, swell);
		}
		DrawDraggedAppSlot(canvas, scene, layout, pointer, bar, slotsLeft);
		DrawTrayDragGhost(canvas, scene, pointer);

		// Lights and labels may extend outside the clipped taskbar.
		if (showGarland)
		{
			DrawGarland(canvas, bar, dpiScale);
		}
		if (pointer.Label is { Length: > 0 } label)
		{
			DrawPointerLabel(canvas, label, pointer.LabelX, raisedBar.Top, layoutWidth);
		}
	}

	public void Dispose()
	{
		DisposeStaticFrame();
		DisposeGarlandSnapshots();
		DisposeBackdropShader();
		_menuFrost?.Dispose();
		_nativeGlass.Dispose();
		DisposeQuickSlotCache();
		_chromaCpu.Dispose();
		_outline?.Dispose();
		_outlineBuilder.Dispose();
		_statusClip?.Dispose();
		_volumePath?.Dispose();
		_bellGlyphPath?.Dispose();
		_quietGlyphPath?.Dispose();
		_dragFadePaint?.Dispose();
		_lightTrayPaint?.Dispose();
		_ownedIconSizes?.Dispose();
		_attentionGlowPaint?.Dispose();
		_iconPaint.Dispose();
		_slotFade.Dispose();
		_fillPaint.Dispose();
		_strokePaint.Dispose();
		_imeGlyph?.Dispose();
		_pinyinGlyph?.Dispose();
		_imeFont?.Dispose();
		_textPaint.Dispose();
		_textShaper.Dispose();
		_primaryFont.Dispose();
		_secondaryFont.Dispose();
		_labelFont.Dispose();
		_timerFont.Dispose();
		_initialFont.Dispose();
		_badgeFont.Dispose();
	}
}
