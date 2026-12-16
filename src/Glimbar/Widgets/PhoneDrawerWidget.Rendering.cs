using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class PhoneDrawerWidget
{
	private readonly record struct ContentKey(PhoneViewSnapshot Snapshot, SKRect Card, TextLayoutEngine Title,
		string Language, SKColor Accent, SKColor Surface, bool Light, PhoneDrawerPart Hovered, bool Confirming);

	private ContentKey _contentKey;
	private SKPicture? _content;
	private SKRoundRect? _codeShape;
	private SKPaint? _scanPaint;

	private void ReleaseContent()
	{
		_content?.Dispose();
		_content = null;
		_contentKey = default;
		_codeShape?.Dispose();
		_codeShape = null;
		_scanPaint?.Dispose();
		_scanPaint = null;
	}

	protected override void Draw(SKCanvas canvas)
	{
		float scale = (float)base.GetDpiScale();
		float width = base.DrawerWindow?.Width ?? 0;
		float height = base.DrawerWindow?.Height ?? 0;
		DrawerLayouts layouts = GetLayouts(scale);
		PhoneViewSnapshot snapshot = _getSnapshot();
		canvas.Clear(SKColors.Transparent);
		SKRect card = new SKRect(0f, 0f, width, height);
		float radius = _drawerCornerRadius * scale;
		DrawWidgetBackground(canvas, card, radius, _cardColor, _fillPaint);
		_strokePaint.Color = GetForegroundColor().WithAlpha(26);
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(card, -0.5f, -0.5f), radius, radius, _strokePaint);

		// The live glass and scan line change independently of the text, QR modules and hit regions.
		var key = new ContentKey(snapshot, card, layouts.Title, GlimbarLocalization.CurrentLanguage.Code,
			_accentColor, _cardColor, _lightSurface, _hoveredPart, _showCloseConfirm);
		if (_content == null || _contentKey != key)
		{
			ReleaseContent();
			using var recorder = new SKPictureRecorder();
			DrawContent(recorder.BeginRecording(card), snapshot, width, height, scale, layouts);
			_content = recorder.EndRecording();
			_contentKey = key;
		}
		canvas.DrawPicture(_content);
		UpdateScanTimer(LiquidMorphController.AnimationsEnabled && snapshot.State.Modules.Length > 0
			&& snapshot.State.Downloads == 0 && snapshot.State.Uploads == 0);
		if (_refreshTimer != null)
		{
			DrawScanLine(canvas, _codeShape!, scale);
		}
	}

	private void DrawContent(SKCanvas canvas, PhoneViewSnapshot snapshot, float width, float height, float scale, DrawerLayouts layouts)
	{
		float padding = _contentPadding * scale;
		float headerHeight = _headerHeight * scale;
		DrawHeader(canvas, snapshot, width, headerHeight, padding, scale, layouts.Title);
		_primaryBounds = new SKRect(padding, height - padding - _rowHeight * scale, width - padding, height - padding);
		if (!_showCloseConfirm)
		{
			DrawDoneButton(canvas, scale, layouts.Body);
		}
		float contentWidth = width - padding * 2f;
		List<PhoneDrawerRow> rows = BuildRows(snapshot, contentWidth, scale, layouts);
		float rowsHeight = rows.Sum(row => row.Height);
		float codeSize = Math.Min(Math.Max(_primaryBounds.Top - 14f * scale - headerHeight - rowsHeight - 16f * scale, _cardMinHeight * scale), contentWidth);
		SKRect codeBounds = SKRect.Create((width - codeSize) / 2f, headerHeight, codeSize, codeSize);
		DrawShareCode(canvas, snapshot.State, codeBounds, scale);
		canvas.Save();
		float clipBottom = _primaryBounds.Top - 6f * scale;
		canvas.ClipRect(new SKRect(0f, codeBounds.Bottom, width, clipBottom));
		float rowTop = codeBounds.Bottom + 16f * scale;
		_networkBounds = SKRect.Empty;
		_clipboardBounds = SKRect.Empty;
		foreach (PhoneDrawerRow row in rows)
		{
			DrawRow(canvas, row, padding, rowTop, scale);
			SKRect hitBounds = new SKRect(padding - 4f * scale, rowTop - 2f * scale, width - padding + 4f * scale, rowTop + (float)row.Lines * row.Text.GetLineHeight() + 2f * scale);
			if (rowTop + (float)row.Lines * row.Text.GetLineHeight() <= clipBottom)
			{
				if (row.Hit == PhoneDrawerPart.Network)
				{
					_networkBounds = hitBounds;
				}
				else if (row.Hit == PhoneDrawerPart.Clipboard)
				{
					_clipboardBounds = hitBounds;
				}
			}
			rowTop += row.Height;
		}
		canvas.Restore();
		if (_showCloseConfirm)
		{
			_networkBounds = (_clipboardBounds = SKRect.Empty);
			DrawCloseConfirm(canvas, width, padding, scale, layouts);
		}
	}

	private void DrawHeader(SKCanvas canvas, PhoneViewSnapshot snapshot, float width, float headerHeight, float padding, float scale, TextLayoutEngine title)
	{
		string text = (snapshot.State.Receiving ? GlimbarLocalization.Translate("Receive from your phone") : GlimbarLocalization.Translate("Send to your phone"));
		float closeSize = 24f * scale;
		_closeBounds = SKRect.Create(width - 10f * scale - closeSize, (headerHeight - closeSize) / 2f, closeSize, closeSize);
		float x = padding;
		float baseline = headerHeight / 2f + title.FontSize * 0.36f;
		_textPaint.Color = GetForegroundColor();
		foreach (ShapedTextRun run in title.ShapeEllipsizedText(text, true, _closeBounds.Left - padding - 8f * scale))
		{
			title.DrawRun(canvas, run, x, baseline, _textPaint);
			x += run.Width;
		}
		if (_hoveredPart == PhoneDrawerPart.Close)
		{
			_fillPaint.Color = _dangerColor;
			canvas.DrawOval(_closeBounds, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, _closeBounds.MidX, _closeBounds.MidY, 14f * scale, SKColors.White);
		}
		else
		{
			_strokePaint.Color = GetForegroundColor().WithAlpha(46);
			_strokePaint.StrokeWidth = 1f;
			canvas.DrawOval(SKRect.Inflate(_closeBounds, -0.5f, -0.5f), _strokePaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, _closeBounds.MidX, _closeBounds.MidY, 14f * scale, GetForegroundColor().WithAlpha(216));
		}
	}

	private void DrawShareCode(SKCanvas canvas, PhoneShareState state, SKRect bounds, float scale)
	{
		_fillPaint.Color = SKColors.White;
		_codeShape = new SKRoundRect(bounds, 12f * scale);
		canvas.DrawRoundRect(_codeShape, _fillPaint);
		int moduleCount = state.Modules.Length;
		if (moduleCount == 0)
		{
			return;
		}
		float padding = 10f * scale;
		float moduleSize = MathF.Max(1f, MathF.Floor((bounds.Width - padding * 2f) / (float)moduleCount));
		float left = MathF.Round(bounds.Left + (bounds.Width - moduleSize * (float)moduleCount) / 2f);
		float top = MathF.Round(bounds.Top + (bounds.Height - moduleSize * (float)moduleCount) / 2f);
		_fillPaint.Color = SKColors.Black;
		_fillPaint.IsAntialias = false;
		for (int row = 0; row < moduleCount; row++)
		{
			for (int column = 0; column < moduleCount; column++)
			{
				if (state.Modules[row][column])
				{
					canvas.DrawRect(left + (float)column * moduleSize, top + (float)row * moduleSize, moduleSize, moduleSize, _fillPaint);
				}
			}
		}
		_fillPaint.IsAntialias = true;
		float cornerLength = bounds.Width * 0.12f;
		float outset = 5f * scale;
		SKRect cornerBounds = SKRect.Inflate(bounds, outset, outset);
		_strokePaint.Color = _accentColor;
		_strokePaint.StrokeWidth = 2.5f * scale;
		_strokePaint.StrokeCap = SKStrokeCap.Round;
		(float, float, int, int)[] corners = new (float, float, int, int)[4]
		{
			(cornerBounds.Left, cornerBounds.Top, 1, 1),
			(cornerBounds.Right, cornerBounds.Top, -1, 1),
			(cornerBounds.Left, cornerBounds.Bottom, 1, -1),
			(cornerBounds.Right, cornerBounds.Bottom, -1, -1)
		};
		foreach (var (x, y, directionX, directionY) in corners)
		{
			canvas.DrawLine(x, y, x + (float)directionX * cornerLength, y, _strokePaint);
			canvas.DrawLine(x, y, x, y + (float)directionY * cornerLength, _strokePaint);
		}
	}

	private void DrawScanLine(SKCanvas canvas, SKRoundRect codeShape, float scale)
	{
		SKRect bounds = codeShape.Rect;
		float progress = (float)(_clock.GetElapsedTime(_startTime).TotalSeconds % 2.6 / 2.6);
		float scanY = bounds.Top + bounds.Height * (0.5f - 0.5f * MathF.Cos(progress * MathF.PI * 2f));
		float halfHeight = 22f * scale;
		if (_scanPaint is null)
		{
			using var shader = SKShader.CreateLinearGradient(new SKPoint(0f, -halfHeight), new SKPoint(0f, halfHeight),
				[_accentColor.WithAlpha(0), _accentColor.WithAlpha(85), _accentColor.WithAlpha(0)], SKShaderTileMode.Clamp);
			_scanPaint = new SKPaint { Shader = shader };
		}
		canvas.Save();
		canvas.ClipRoundRect(codeShape, SKClipOperation.Intersect, antialias: true);
		canvas.Translate(0f, scanY);
		canvas.DrawRect(new SKRect(bounds.Left, -halfHeight, bounds.Right, halfHeight), _scanPaint);
		canvas.Restore();
	}

	private void DrawRow(SKCanvas canvas, PhoneDrawerRow row, float x, float y, float scale)
	{
		TextLayoutEngine layout = row.Text;
		if (row.Bullet)
		{
			_fillPaint.Color = _accentColor;
			float bulletSize = 4f * scale;
			canvas.DrawRect(SKRect.Create(x + 3f * scale, y + (layout.GetLineHeight() - bulletSize) / 2f, bulletSize, bulletSize), _fillPaint);
		}
		foreach (PlacedRun placedRun in row.Runs)
		{
			_textPaint.Color = ((row.Hit != PhoneDrawerPart.None && _hoveredPart == row.Hit) ? placedRun.Color.WithAlpha(byte.MaxValue) : placedRun.Color);
			float baseline = y + (float)placedRun.Line * layout.GetLineHeight() + (layout.GetLineHeight() - layout.FontSize) / 2f + layout.Ascent * 0.92f;
			layout.DrawRun(canvas, placedRun.Run, x + placedRun.X, baseline, _textPaint);
		}
		if (row.Hit != PhoneDrawerPart.None && _hoveredPart == row.Hit)
		{
			float underlineWidth = (from run in row.Runs
									where run.Line == row.Lines - 1
									select run.X + run.Run.Width).DefaultIfEmpty(0f).Max();
			float underlineY = y + (float)row.Lines * layout.GetLineHeight() - 3f * scale;
			_strokePaint.Color = _accentColor;
			_strokePaint.StrokeWidth = 1f * scale;
			canvas.DrawLine(x, underlineY, x + underlineWidth, underlineY, _strokePaint);
		}
	}

	private void DrawCloseConfirm(SKCanvas canvas, float width, float padding, float scale, DrawerLayouts layouts)
	{
		float gap = 8f * scale;
		float top = _primaryBounds.Top - layouts.Caption.FontSize * 1.5f - layouts.Body.FontSize * 1.4f - gap;
		_fillPaint.Color = _cardColor.WithAlpha(byte.MaxValue);
		canvas.DrawRect(new SKRect(0f, top - 6f * scale, width, _primaryBounds.Top - 4f * scale), _fillPaint);
		float baseline = top + layouts.Body.FontSize;
		float x = padding;
		_textPaint.Color = GetForegroundColor();
		foreach (ShapedTextRun run in layouts.Body.ShapeEllipsizedText(GlimbarLocalization.Translate("Close and disconnect your phone?"), true, width - padding * 2f))
		{
			layouts.Body.DrawRun(canvas, run, x, baseline, _textPaint);
			x += run.Width;
		}
		baseline += layouts.Caption.FontSize * 1.45f;
		x = padding;
		_textPaint.Color = GetForegroundColor().WithAlpha(153);
		foreach (ShapedTextRun run in layouts.Caption.ShapeEllipsizedText(GlimbarLocalization.Translate("Its page stops working on your phone."), false, width - padding * 2f))
		{
			layouts.Caption.DrawRun(canvas, run, x, baseline, _textPaint);
			x += run.Width;
		}
		float buttonWidth = (_primaryBounds.Width - gap) / 2f;
		_keepOpenBounds = new SKRect(_primaryBounds.Left, _primaryBounds.Top, _primaryBounds.Left + buttonWidth, _primaryBounds.Bottom);
		_confirmBounds = new SKRect(_keepOpenBounds.Right + gap, _primaryBounds.Top, _primaryBounds.Right, _primaryBounds.Bottom);
		_fillPaint.Color = ((_hoveredPart == PhoneDrawerPart.KeepOpen) ? GetPrimaryButtonHoverColor() : GetForegroundColor());
		DrawButton(canvas, layouts.Body, _keepOpenBounds, GlimbarLocalization.Translate("Keep open"), GetPrimaryButtonTextColor(), 12f * scale);
		_fillPaint.Color = ((_hoveredPart == PhoneDrawerPart.ConfirmClose) ? _dangerColor.WithAlpha(byte.MaxValue) : _dangerColor.WithAlpha(216));
		DrawButton(canvas, layouts.Body, _confirmBounds, GlimbarLocalization.Translate("Close"), SKColors.White, 12f * scale);
	}

	private void DrawDoneButton(SKCanvas canvas, float scale, TextLayoutEngine body)
	{
		_fillPaint.Color = _hoveredPart == PhoneDrawerPart.Done ? GetPrimaryButtonHoverColor() : GetForegroundColor();
		DrawButton(canvas, body, _primaryBounds, GlimbarLocalization.Translate("Disconnect"), GetPrimaryButtonTextColor(), 16f * scale);
	}

	private void DrawButton(SKCanvas canvas, TextLayoutEngine body, SKRect bounds, string text, SKColor color, float inset)
	{
		using var shape = new SKRoundRect(bounds, bounds.Height / 2f);
		canvas.DrawRoundRect(shape, _fillPaint);
		var runs = body.ShapeEllipsizedText(text, true, bounds.Width - inset);
		float x = bounds.MidX - runs.Sum(run => run.Width) / 2f;
		float baseline = bounds.MidY + body.FontSize * 0.36f;
		_textPaint.Color = color;
		foreach (ShapedTextRun run in runs)
		{
			body.DrawRun(canvas, run, x, baseline, _textPaint);
			x += run.Width;
		}
	}
}
