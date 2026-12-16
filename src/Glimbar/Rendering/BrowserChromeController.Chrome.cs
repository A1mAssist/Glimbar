using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const float ToolbarHeight = 44;
	private const float PageInset = 8;
	private const float ButtonSize = 30;
	private const int MaxDrawFailures = 4;
	private const int MaxGpuTimeouts = 40;
	private static readonly SKColor StopHoverColor = new(232, 59, 48);
	private readonly SKPaint _fill = new() { IsAntialias = true };
	private readonly SKPaint _textPaint = new() { IsAntialias = true };
	private readonly SKPaint _outline = new()
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeCap = SKStrokeCap.Round,
		StrokeJoin = SKStrokeJoin.Round,
		StrokeWidth = 1
	};
	private SKFont? _font;
	private SKTypeface? _fallbackTypeface;
	private string? _fontFile;
	private TextShaperCache _text = new();
	private float _fontScale;
	private int _drawFailures;
	private int _gpuTimeouts;
	private bool _drawing;
	private Timer? _drawRetryTimer;
	private BrowserChromeHitPart _hovered;
	private int _pinnedIconIndex = -1;

	private SKColor Foreground => _theme.LightSurface ? new SKColor(28, 28, 30) : IslandRenderer.LightInk;
	private SKColor SelectedForeground => _theme.LightSurface ? IslandRenderer.LightInk : IslandRenderer.DarkInk;
	private SKColor SelectedHoverColor => _theme.LightSurface ? new SKColor(58, 58, 60) : new SKColor(220, 217, 210);
	private string PinLabel => GlimbarLocalization.Translate(_pinFeedbackAt > 0 ? "Added" : "Add site");

	private void ResetFontCache()
	{
		_text.Dispose();
		_text = new TextShaperCache();
		_font?.Dispose();
		_font = null;
		_fallbackTypeface?.Dispose();
		_fallbackTypeface = null;
		_fontFile = null;
		_fontScale = 0;
	}

	[MemberNotNull(nameof(_font))]
	private void EnsureChromeFont(float scale)
	{
		if (_font != null && _fontFile == FontCatalog.SelectedFontFile && Math.Abs(_fontScale - scale) < 0.01f)
		{
			return;
		}
		ResetFontCache();
		_fontScale = scale;
		_fontFile = FontCatalog.SelectedFontFile;
		var face = FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal);
		if (face == null)
		{
			face = _fallbackTypeface = SKTypeface.FromFamilyName("Segoe UI Variable Text") ?? SKTypeface.FromFamilyName("Segoe UI");
		}
		_font = new SKFont(face, 12 * scale)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = FontCatalog.GetHintingMode(face)
		};
	}

	private bool ShouldShowPinButton()
	{
		if (_pinFeedbackAt > 0)
		{
			return true;
		}
		if (_videoOnly) return false;
		string? source = ActivePage?.Source;
		if (string.IsNullOrEmpty(source))
		{
			return false;
		}
		try
		{
			return IsKnownUrl?.Invoke(source) != true;
		}
		catch (Exception ex)
		{
			AppLogger.Log("Add site: " + ex.Message);
			return true;
		}
	}

	private BrowserChromeLayout BuildChromeLayout()
	{
		float scale = (float)DpiScale;
		EnsureChromeFont(scale);
		float pinWidth = ShouldShowPinButton() ? (10 + 14 + 5 + 12) * scale + _text.MeasureText(PinLabel, _font) : 0;
		return CalculateChromeLayout(_window?.Width ?? 0, _window?.Height ?? 0, scale, (float)_cornerRadius,
			pinWidth, _extensions.Count > 0, _pinnedExtensions.Length);
	}

	internal static BrowserChromeLayout CalculateChromeLayout(float width, float height, float scale, float cornerRadius,
		float pinWidth, bool showExtensions, int pinnedCount)
	{
		float toolbar = ToolbarHeight * scale;
		float inset = PageInset * scale;
		float size = ButtonSize * scale;
		float gap = 4 * scale;
		float top = (toolbar - size) / 2;
		var grip = SKRect.Create(10 * scale, top, 14 * scale, size);
		var back = SKRect.Create(grip.Right + gap, top, size, size);
		var stop = SKRect.Create(width - 10 * scale - size, top, size, size);
		float right = stop.Left;
		SKRect TakeButton(float buttonWidth)
		{
			right -= gap + buttonWidth;
			return SKRect.Create(right, top, buttonWidth, size);
		}
		var hide = TakeButton(size);
		var pin = pinWidth > 0 ? TakeButton(pinWidth) : SKRect.Empty;
		var video = TakeButton(size);
		var puzzle = showExtensions ? TakeButton(size) : SKRect.Empty;
		SKRect[] icons = showExtensions && pinnedCount > 0 ? new SKRect[Math.Min(pinnedCount, MaxPinnedExtensions)] : [];
		for (int i = 0; i < icons.Length; i++)
		{
			icons[i] = TakeButton(size);
		}
		float addressLeft = back.Right + gap;
		float addressHeight = 26 * scale;
		var address = new SKRect(addressLeft, (toolbar - addressHeight) / 2,
			Math.Max(addressLeft + 20 * scale, right - gap), (toolbar + addressHeight) / 2);
		var page = new SKRect(inset, toolbar, Math.Max(inset + 1, width - inset), Math.Max(toolbar + 1, height - inset));
		float radius = cornerRadius * scale;
		return new BrowserChromeLayout(grip, back, address, video, pin, hide, stop, page, radius,
			Math.Max(4 * scale, radius - inset), 6 * scale, scale, puzzle, icons);
	}

	private void RenderChromeFrame()
	{
		if (_renderer == null || _window is not { Width: > 0, Height: > 0 } || !_isVisible || _drawing || _recoverAfterMoveResize)
		{
			return;
		}
		_resizePending |= _renderer.Width != _window.Width || _renderer.Height != _window.Height;
		if (_inMoveResize && _resizePending) return;
		if (_glassEnabled)
		{
			UpdateGlassCapture();
		}
		_drawing = true;
		try
		{
			if (_resizePending)
			{
				_renderer.Resize(_window.Width, _window.Height);
				UpdatePlayerLayout();
				_resizePending = _renderer.Width != _window.Width || _renderer.Height != _window.Height;
				if (_resizePending)
				{
					ScheduleDrawRetry();
					return;
				}
			}
			_renderer.RenderFrame(DrawChrome);
			_drawRetryTimer?.Dispose();
			_drawRetryTimer = null;
			if (_resizePending) ScheduleDrawRetry();
			_drawFailures = 0;
			_gpuTimeouts = 0;
		}
		catch (TimeoutException ex) when (!_renderer.IsDeviceLost())
		{
			if (_gpuTimeouts++ == 0)
			{
				AppLogger.Log("Web player draw waited on a busy GPU: " + ex.Message);
			}
			if (_gpuTimeouts >= MaxGpuTimeouts)
			{
				_gpuTimeouts = 0;
				RecoverPlayer();
			}
			else
			{
				ScheduleDrawRetry();
			}
		}
		catch (Exception ex)
		{
			if (_drawFailures == 0)
			{
				AppLogger.Log("Web player draw: " + ex.Message);
			}
			if (_renderer.IsDeviceLost() || ex is TimeoutException || ++_drawFailures >= MaxDrawFailures)
			{
				RecoverPlayer();
			}
			else
			{
				ScheduleDrawRetry();
			}
		}
		finally
		{
			_drawing = false;
		}
	}

	private void ScheduleDrawRetry()
	{
		_drawRetryTimer?.Dispose();
		var window = _window;
		_drawRetryTimer = new Timer(_ => UiDispatcher.Post(() =>
		{
			if (window == _window)
			{
				RenderChromeFrame();
			}
		}), null, RetryDelayMs, Timeout.Infinite);
	}

	private void DrawChrome(SKCanvas canvas)
	{
		var layout = BuildChromeLayout();
		if (_window is null || _font is not { } font) return;
		canvas.Clear(SKColors.Transparent);
		var bounds = SKRect.Create(_window.Width, _window.Height);
		_fill.Color = _theme.Pill.WithAlpha(255);
		using (CapturedFrame frame = _glassEnabled ? _glassCapture.AcquireFrame() : default)
		{
			if (!LiquidGlassShader.TryDrawGlassRoundedRect(canvas, bounds, layout.Radius, layout.Scale, frame.Backdrop, _theme.Pill, _glassCapture.GetWindowScreenOrigin()))
			{
				canvas.DrawRoundRect(bounds, layout.Radius, layout.Radius, _fill);
			}
		}
		_outline.Color = Foreground.WithAlpha(26);
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), layout.Radius, layout.Radius, _outline);
		using var page = new SKRoundRect();
		var top = new SKPoint(layout.PageTopRadius, layout.PageTopRadius);
		var bottom = new SKPoint(layout.PageRadius, layout.PageRadius);
		page.SetRectRadii(layout.Page, (ReadOnlySpan<SKPoint>)[top, top, bottom, bottom]);
		canvas.DrawRoundRect(page, _fill);
		DrawGrip(canvas, layout);
		DrawButton(canvas, layout.Back, BrowserChromeHitPart.Back, GlimbarIcon.ArrowLeft, layout.Scale);
		DrawButton(canvas, layout.Video, BrowserChromeHitPart.Video, GlimbarIcon.PictureInPicture, layout.Scale, _videoOnly);
		if (!layout.Pin.IsEmpty)
		{
			DrawPinButton(canvas, layout.Pin, layout.Scale, font);
		}
		if (!layout.Puzzle.IsEmpty)
		{
			DrawButton(canvas, layout.Puzzle, BrowserChromeHitPart.Extensions, GlimbarIcon.Puzzle, layout.Scale, _panelOpen && _popupExtensionId == null);
		}
		DrawPinnedExtensions(canvas, layout);
		DrawButton(canvas, layout.Hide, BrowserChromeHitPart.Hide, GlimbarIcon.Minus, layout.Scale);
		DrawButton(canvas, layout.Stop, BrowserChromeHitPart.Stop, GlimbarIcon.X, layout.Scale);
		DrawAddressBar(canvas, layout, font);
	}

	private void DrawGrip(SKCanvas canvas, BrowserChromeLayout layout)
	{
		_fill.Color = Foreground.WithAlpha((byte)(_hovered == BrowserChromeHitPart.Grip ? 208 : 128));
		float step = 4 * layout.Scale;
		for (int column = 0; column < 2; column++)
		{
			for (int row = -1; row <= 1; row++)
			{
				canvas.DrawCircle(layout.Grip.MidX + (column - 0.5f) * step, layout.Grip.MidY + row * step, 1.1f * layout.Scale, _fill);
			}
		}
	}

	private void DrawPill(SKCanvas canvas, SKRect bounds, SKColor? fill, byte borderAlpha)
	{
		float radius = bounds.Height / 2;
		if (fill.HasValue)
		{
			_fill.Color = fill.Value;
			canvas.DrawRoundRect(bounds, radius, radius, _fill);
		}
		if (borderAlpha != 0)
		{
			_outline.Color = Foreground.WithAlpha(borderAlpha);
			canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius, radius, _outline);
		}
	}

	private void DrawButton(SKCanvas canvas, SKRect bounds, BrowserChromeHitPart part, GlimbarIcon icon, float scale, bool selected = false)
	{
		bool hovered = _hovered == part;
		if (part == BrowserChromeHitPart.Stop && hovered)
		{
			_fill.Color = StopHoverColor;
			canvas.DrawOval(bounds, _fill);
			IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, 15 * scale, SKColors.White);
			return;
		}
		SKColor? fill = hovered ? Foreground.WithAlpha(20) : null;
		if (selected)
		{
			fill = hovered ? SelectedHoverColor : Foreground;
		}
		DrawPill(canvas, bounds, fill, (byte)(selected ? 0 : 46));
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, 15 * scale, selected ? SelectedForeground : Foreground.WithAlpha(216));
	}

	private void DrawPinnedExtensions(SKCanvas canvas, BrowserChromeLayout layout)
	{
		for (int i = 0; i < layout.PinnedIcons.Length; i++)
		{
			var bounds = layout.PinnedIcons[i];
			var view = _pinnedExtensions[i];
			if (_hovered == BrowserChromeHitPart.PinnedExtension && _pinnedIconIndex == i)
			{
				_fill.Color = Foreground.WithAlpha(20);
				canvas.DrawOval(bounds, _fill);
			}
			_outline.Color = Foreground.WithAlpha((byte)(_panelOpen && _popupExtensionId == view.LoadedId ? 192 : 46));
			canvas.DrawOval(SKRect.Inflate(bounds, -0.5f, -0.5f), _outline);
			if (view.Icon != null)
			{
				float size = 16 * layout.Scale;
				var destination = SKRect.Create(bounds.MidX - size / 2, bounds.MidY - size / 2, size, size);
				canvas.DrawImage(view.Icon, destination, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			}
			else
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Puzzle, bounds.MidX, bounds.MidY, 15 * layout.Scale, Foreground.WithAlpha(216));
			}
		}
	}

	private void DrawPinButton(SKCanvas canvas, SKRect bounds, float scale, SKFont font)
	{
		DrawPill(canvas, bounds, _hovered == BrowserChromeHitPart.Pin ? Foreground.WithAlpha(20) : null, 46);
		float iconX = bounds.Left + 17 * scale;
		IconPainter.DrawCenteredIcon(canvas, _pinFeedbackAt > 0 ? GlimbarIcon.Check : GlimbarIcon.Plus,
			iconX, bounds.MidY, 14 * scale, Foreground.WithAlpha(216));
		_textPaint.Color = Foreground.WithAlpha(230);
		_text.DrawText(canvas, PinLabel, iconX + 12 * scale, bounds.MidY + 4.2f * scale, SKTextAlign.Left, font, _textPaint);
	}

	private void DrawAddressBar(SKCanvas canvas, BrowserChromeLayout layout, SKFont font)
	{
		SKRect bounds = layout.Address;
		float scale = layout.Scale;
		byte alpha = (byte)(_editingAddress ? 20 : _hovered == BrowserChromeHitPart.Address ? 16 : 10);
		DrawPill(canvas, bounds, Foreground.WithAlpha(alpha), (byte)(_editingAddress ? 77 : 38));
		float padding = 10 * scale;
		canvas.Save();
		canvas.ClipRect(SKRect.Inflate(bounds, -padding * 0.6f, 0));
		float width = _text.MeasureText(_address, font);
		float x = _editingAddress && width > bounds.Width - 2 * padding ? bounds.Right - padding - width : bounds.Left + padding;
		if (_editingAddress && _addressSelected)
		{
			_fill.Color = _theme.Accent.WithAlpha(102);
			canvas.DrawRect(new SKRect(x, bounds.Top + 4 * scale, x + width, bounds.Bottom - 4 * scale), _fill);
		}
		_textPaint.Color = Foreground.WithAlpha(240);
		_text.DrawText(canvas, _address, x, bounds.MidY + 4 * scale, SKTextAlign.Left, font, _textPaint);
		if (_editingAddress && !_addressSelected)
		{
			_fill.Color = Foreground.WithAlpha(224);
			canvas.DrawRect(new SKRect(x + width + 1, bounds.Top + 5 * scale, x + width + 1 + scale, bounds.Bottom - 5 * scale), _fill);
		}
		canvas.Restore();
	}
}
