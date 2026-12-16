using System;
using System.IO;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawClipboardCard(SKCanvas canvas, SKRect rect, ClipboardEntry entry, int index, float opacity, SKPoint? pointer, Func<string, SKImage?>? thumbnail, bool isCurrent, bool wasCopied, bool isSnippet)
	{
		bool pointerInside = IsPointInRect(pointer, rect);
		float hover = GetHitAlpha(IslandHit.ClipboardItem, pointerInside, index);
		float press = GetHitScale(IslandHit.ClipboardItem, IsPressedHit(IslandHit.ClipboardItem, pointer, rect, index), index);
		RegisterHit(IslandHit.ClipboardItem, rect, index);
		ClipboardContentMatch match = GetClipboardContentMatch(entry);
		(SKColor tint, GlimbarIcon icon, string badge) = entry.IsImage
			? (_clipboardImageGreen, GlimbarIcon.Image, GlimbarLocalization.Translate("Image"))
			: entry.Files is { Count: > 0 } files ? GetClipboardFileBadge(files, entry.Folders) : GetClipboardTextBadge(match);
		DrawClipboardTypeBadge(canvas, rect, hover, press, tint, icon, badge, opacity);
		float headerY = rect.Top + 11f;
		if (isCurrent)
		{
			_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(rect.Right - 8f - MeasureTextWidth(_captionFont, GlimbarLocalization.Translate("Now")) - 6f, headerY, 2.6f, _fillPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Now"), rect.Right - 8f, headerY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		}
		else
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, FormatRelativeTime(entry.At), rect.Right - 8f, headerY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		}
		float badgeOpacity = (1f - hover) * opacity;
		if (badgeOpacity > 0.01f)
		{
			float badgeX = rect.Right - 8f - (isCurrent ? (MeasureTextWidth(_captionFont, GlimbarLocalization.Translate("Now")) + 14f) : MeasureTextWidth(_monoCaptionFont, FormatRelativeTime(entry.At))) - 9f;
			if (entry.Pinned)
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pin, badgeX, headerY, 10f, _pinOrange.WithAlpha((byte)(255f * badgeOpacity)), true);
				badgeX -= 13f;
			}
			if (isSnippet)
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bookmark, badgeX, headerY, 10f, _pinnedMint.WithAlpha((byte)(255f * badgeOpacity)), true);
			}
		}
		SKRect body = new(rect.Left + 9f, rect.Top + 29f, rect.Right - 9f, rect.Bottom - 20f);
		string footer;
		if (entry.ImagePath is { } imagePath)
		{
			DrawImageThumbnail(canvas, rect, thumbnail?.Invoke(imagePath), opacity);
			footer = $"{entry.Width} × {entry.Height}";
		}
		else if (entry.Files is { Count: > 0 } filePaths)
		{
			footer = DrawFileStack(canvas, rect, body, filePaths, entry.Folders, thumbnail, opacity);
		}
		else
		{
			DrawClipboardCardBody(canvas, rect, body, entry, match, opacity);
			footer = match.Type == ClipType.Link ? match.Detail : GlimbarLocalization.TranslateFormat("{0} chars", entry.Text.Length);
		}
		DrawCopiedToast(canvas, rect, footer, wasCopied, opacity, wasCopied ? 1f : (1f - hover));
		canvas.Restore();
		if (isCurrent)
		{
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetAccentColor().WithAlpha((byte)(230f * opacity));
			using SKRoundRect outline = new(SKRect.Inflate(rect, -0.75f, -0.75f), ScaleByPanelFactor(13.25f));
			canvas.DrawRoundRect(outline, _hairlineStrokePaint);
		}
		canvas.Restore();
		DrawClipboardActions(canvas, rect, entry, index, opacity, pointer, pointerInside, hover, isSnippet);
	}

	private void DrawClipboardActions(SKCanvas canvas, SKRect bounds, ClipboardEntry entry, int index, float opacity, SKPoint? pointer, bool pointerInside, float hover, bool isSnippet)
	{
		SKRect snippetButton = SKRect.Create(bounds.Right - 68f, bounds.Bottom - 22f, 20f, 20f);
		SKRect pinButton = SKRect.Create(bounds.Right - 46f, bounds.Bottom - 22f, 20f, 20f);
		SKRect removeButton = SKRect.Create(bounds.Right - 24f, bounds.Bottom - 22f, 20f, 20f);
		bool canSaveSnippet = !entry.IsImage && !entry.IsFiles;
		if (pointerInside || hover > 0.02f)
		{
			float actionOpacity = MathF.Max(hover, 0.4f);
			DrawHoverHighlight(canvas, pinButton, 7f, GetHitAlpha(IslandHit.ClipboardPin, IsPointInRect(pointer, pinButton), index), opacity);
			DrawHoverHighlight(canvas, removeButton, 7f, GetHitAlpha(IslandHit.ClipboardRemove, IsPointInRect(pointer, removeButton), index), opacity);
			DrawCloseIcon(canvas, removeButton.MidX, removeButton.MidY, 2.5f, GetForegroundColor().WithAlpha((byte)(192f * actionOpacity * opacity)));
			if (canSaveSnippet)
			{
				DrawHoverHighlight(canvas, snippetButton, 7f, GetHitAlpha(IslandHit.ClipboardSnippet, IsPointInRect(pointer, snippetButton), index), opacity);
			}
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pin, pinButton.MidX, pinButton.MidY, 12f, (entry.Pinned ? _pinOrange : GetForegroundColor()).WithAlpha((byte)((entry.Pinned ? (255f * hover) : (192f * actionOpacity)) * opacity)), entry.Pinned);
			if (canSaveSnippet)
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bookmark, snippetButton.MidX, snippetButton.MidY, 12f, (isSnippet ? _pinnedMint : GetForegroundColor()).WithAlpha((byte)((isSnippet ? (255f * hover) : (192f * actionOpacity)) * opacity)), isSnippet);
			}
		}
		if (pointerInside)
		{
			if (entry.PicturePath != null)
			{
				DrawCopyTextButton(canvas, bounds, index, opacity, pointer, MathF.Max(hover, 0.5f));
			}
			RegisterHit(IslandHit.ClipboardPin, SKRect.Inflate(pinButton, 1f, 1f), index);
			RegisterHit(IslandHit.ClipboardRemove, SKRect.Inflate(removeButton, 1f, 1f), index);
			if (canSaveSnippet)
			{
				RegisterHit(IslandHit.ClipboardSnippet, SKRect.Inflate(snippetButton, 1f, 1f), index);
			}
		}
	}

	private void DrawSnippetCard(SKCanvas canvas, SKRect bounds, Snippet snippet, int index, float opacity, SKPoint? pointer, bool wasCopied)
	{
		bool pointerInside = IsPointInRect(pointer, bounds);
		float hover = GetHitAlpha(IslandHit.SnippetItem, pointerInside, index);
		float press = GetHitScale(IslandHit.SnippetItem, IsPressedHit(IslandHit.SnippetItem, pointer, bounds, index), index);
		RegisterHit(IslandHit.SnippetItem, bounds, index);
		string title = snippet.Name.Trim();
		if (title.Length == 0) title = ClipboardCaptureFilter.BuildSnippetLabel(snippet.Text);
		DrawClipboardTypeBadge(canvas, bounds, hover, press, _pinnedMint, GlimbarIcon.Bookmark, EllipsizeText(title, _captionFont, bounds.Width - 32f), opacity);
		SKRect body = new SKRect(bounds.Left + 9f, bounds.Top + 29f, bounds.Right - 9f, bounds.Bottom - 20f);
		string[] lines = WrapPreviewText(GetSnippetText(snippet), _captionFont, body.Width, 5);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		for (int i = 0; i < lines.Length; i++)
		{
			DrawText(canvas, lines[i], body.Left, body.Top + 10f + i * 13.5f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		DrawCopiedToast(canvas, bounds, GlimbarLocalization.TranslateFormat("{0} chars", snippet.Text.Length), wasCopied, opacity, wasCopied ? 1f : (1f - hover));
		canvas.Restore();
		canvas.Restore();
		if (pointerInside || !(hover <= 0.02f))
		{
			SKRect removeButton = SKRect.Create(bounds.Right - 24f, bounds.Bottom - 22f, 20f, 20f);
			DrawHoverHighlight(canvas, removeButton, 7f, GetHitAlpha(IslandHit.SnippetRemove, IsPointInRect(pointer, removeButton), index), opacity);
			DrawCloseIcon(canvas, removeButton.MidX, removeButton.MidY, 2.5f, GetForegroundColor().WithAlpha((byte)(192f * MathF.Max(hover, 0.4f) * opacity)));
			if (pointerInside)
			{
				RegisterHit(IslandHit.SnippetRemove, SKRect.Inflate(removeButton, 1f, 1f), index);
			}
		}
	}

	private void DrawClipboardTypeBadge(SKCanvas canvas, SKRect bounds, float hover, float press, SKColor tint, GlimbarIcon icon, string label, float opacity)
	{
		canvas.Save();
		canvas.Translate(0f, -2f * hover);
		float scale = 1f - 0.04f * press;
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		using SKRoundRect card = new(bounds, ScaleByPanelFactor(14f));
		if (hover > 0.01f)
		{
			DrawCardShadow(canvas, bounds, 14f, opacity * hover, hover);
		}
		_fillPaint.Color = BlendColor(Theme.Pill, GetContrastColor(), 0.07f + 0.03f * hover).WithAlpha((byte)(255f * opacity));
		canvas.DrawRoundRect(card, _fillPaint);
		canvas.Save();
		canvas.ClipRoundRect(card, SKClipOperation.Intersect, antialias: true);
		SKRect header = new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Top + 22f);
		_fillPaint.Color = tint.WithAlpha((byte)((46f + 20f * hover) * opacity));
		canvas.DrawRect(header, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, header.Left + 13f, header.MidY, 11.5f, tint.WithAlpha((byte)(255f * opacity)));
		_textPaint.Color = tint.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label, header.Left + 23f, header.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawCopiedToast(SKCanvas canvas, SKRect bounds, string detail, bool wasCopied, float opacity, float visibility = 1f)
	{
		opacity *= Math.Clamp(visibility, 0f, 1f);
		if (opacity <= 0.01f) return;

		float baseline = bounds.Bottom - 7f;
		if (wasCopied)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Check, bounds.Left + 15f, baseline - 4f, 12f, _liveGreen.WithAlpha((byte)(255f * opacity)));
			_textPaint.Color = _liveGreen.WithAlpha((byte)(255f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Copied"), bounds.Left + 24f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
		else
		{
			_textPaint.Color = GetMutedTextColor(102, opacity);
			DrawText(canvas, EllipsizeText(detail, _captionFont, bounds.Width - 18f), bounds.Left + 9f, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private void DrawCopyTextButton(SKCanvas canvas, SKRect bounds, int index, float opacity, SKPoint? pointer, float visibility)
	{
		string label = GlimbarLocalization.Translate("Copy text");
		SKRect button = SKRect.Create(bounds.Left + 8f, bounds.Bottom - 46f, MeasureTextWidth(_captionFont, label) + 30f, 22f);
		float hover = GetHitAlpha(IslandHit.ClipboardText, IsPointInRect(pointer, button), index);
		_fillPaint.Color = SKColors.Black.WithAlpha((byte)((176f + 48f * hover) * visibility * opacity));
		using SKRoundRect background = new(button, ScaleByPanelFactor(11f));
		canvas.DrawRoundRect(background, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Type, button.Left + 13f, button.MidY, 12f, GetForegroundColor().WithAlpha((byte)(255f * visibility * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * visibility * opacity));
		DrawText(canvas, label, button.Left + 23f, button.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		RegisterHit(IslandHit.ClipboardText, button, index);
	}

	private void DrawClipboardCardBody(SKCanvas canvas, SKRect bounds, SKRect body, ClipboardEntry entry, ClipboardContentMatch match, float opacity)
	{
		ClipboardTextCache cache = GetClipboardTextCache(entry);
		string text = cache.TrimmedText;
		switch (match.Type)
		{
			case ClipType.Colour:
				{
					SKColor swatch = new SKColor((byte)(match.Rgb >> 16), (byte)(match.Rgb >> 8), (byte)match.Rgb);
					SKRect swatchBounds = new SKRect(bounds.Left, bounds.Top + 22f, bounds.Right, bounds.Bottom - 18f);
					_fillPaint.Color = swatch.WithAlpha((byte)(255f * opacity));
					canvas.DrawRect(swatchBounds, _fillPaint);
					bool lightBackground = 0.2126f * swatch.Red + 0.7152f * swatch.Green + 0.0722f * swatch.Blue > 150f;
					_textPaint.Color = (lightBackground ? GetInvertedForegroundColor() : SKColors.White).WithAlpha((byte)(240f * opacity));
					DrawText(canvas, match.Detail, swatchBounds.Left + 10f, swatchBounds.Bottom - 10f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
					return;
				}
			case ClipType.Link:
				{
					_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
					DrawText(canvas, EllipsizeText(match.Detail, _bodyFont, body.Width), body.Left, body.Top + 12f, SKTextAlign.Left, _bodyFont, _textPaint);
					if (cache.PathAndQuery == null)
					{
						string address = text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + text : text;
						cache.PathAndQuery = Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ? uri.PathAndQuery.TrimEnd('/') : "";
					}
					string pathAndQuery = cache.PathAndQuery;
					string[] lines = WrapPreviewText((pathAndQuery.Length > 1) ? pathAndQuery : "/", _captionFont, body.Width, 3);
					_textPaint.Color = GetMutedTextColor(128, opacity);
					for (int i = 0; i < lines.Length; i++)
					{
						DrawText(canvas, lines[i], body.Left, body.Top + 28f + i * 13f, SKTextAlign.Left, _captionFont, _textPaint);
					}
					return;
				}
			case ClipType.Code:
				{
					string[] lines = WrapPreviewText(text, _monoCaptionFont, body.Width - 2f, 4);
					for (int i = 0; i < lines.Length; i++)
					{
						string line = lines[i];
						int commandEnd = ((i == 0 && match.Detail == "command") ? line.IndexOf(' ') : (-1));
						float baseline = body.Top + 10f + i * 14f;
						if (commandEnd > 0)
						{
							string command = line[..commandEnd];
							_textPaint.Color = new SKColor(218, 143, byte.MaxValue).WithAlpha((byte)(255f * opacity));
							DrawText(canvas, command, body.Left, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
							_textPaint.Color = GetForegroundColor().WithAlpha((byte)(224f * opacity));
							DrawText(canvas, line[commandEnd..], body.Left + MeasureTextWidth(_monoCaptionFont, command), baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
						}
						else
						{
							_textPaint.Color = GetForegroundColor().WithAlpha((byte)(224f * opacity));
							DrawText(canvas, line, body.Left, baseline, SKTextAlign.Left, _monoCaptionFont, _textPaint);
						}
					}
					return;
				}
			case ClipType.Path:
				{
					string fileName = Path.GetFileName(text.TrimEnd(new char[2] { '\\', '/' }));
					IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Folder, body.Left + 8f, body.Top + 8f, 15f, new SKColor(byte.MaxValue, 196, 61).WithAlpha((byte)(255f * opacity)));
					_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
					string[] lines = WrapPreviewText((fileName.Length > 0) ? fileName : text, _captionFont, body.Width, 2);
					for (int i = 0; i < lines.Length; i++)
					{
						DrawText(canvas, lines[i], body.Left, body.Top + 32f + i * 13f, SKTextAlign.Left, _captionFont, _textPaint);
					}
					_textPaint.Color = GetMutedTextColor(115, opacity);
					DrawText(canvas, EllipsizeText(match.Detail, _captionFont, body.Width), body.Left, body.Top + 34f + lines.Length * 13f, SKTextAlign.Left, _captionFont, _textPaint);
					return;
				}
		}
		bool shortText = text.Length <= 28 && !text.Contains('\n');
		SKFont font = shortText ? _bodyFont : _captionFont;
		string[] preview = WrapPreviewText(text, font, body.Width, shortText ? 3 : 5);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)((shortText ? 240f : 230f) * opacity));
		float firstBaseline = body.Top + (shortText ? 13f : 10f);
		float lineHeight = shortText ? 17f : 13.5f;
		for (int i = 0; i < preview.Length; i++)
		{
			DrawText(canvas, preview[i], body.Left, firstBaseline + i * lineHeight, SKTextAlign.Left, font, _textPaint);
		}
	}
}
