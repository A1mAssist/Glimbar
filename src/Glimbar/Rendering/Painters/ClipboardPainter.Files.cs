using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class ClipboardPainter
{
	private readonly Dictionary<(SKRect Bounds, SKColor Start, SKColor End), SKShader> _clipboardFileGradientShaders = new();

	private SKShader GetClipboardFileGradient(SKRect bounds, SKColor start, SKColor end)
	{
		var key = (bounds, start, end);
		if (_clipboardFileGradientShaders.TryGetValue(key, out SKShader? shader))
		{
			return shader;
		}
		if (_clipboardFileGradientShaders.Count >= 32)
		{
			ClearClipboardFileGradientShaders();
		}
		shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Right, bounds.Bottom), new SKColor[2] { start, end }, SKShaderTileMode.Clamp);
		_clipboardFileGradientShaders[key] = shader;
		return shader;
	}

	private void ClearClipboardFileGradientShaders()
	{
		foreach (SKShader shader in _clipboardFileGradientShaders.Values)
		{
			shader.Dispose();
		}
		_clipboardFileGradientShaders.Clear();
	}

	private (SKColor Tint, GlimbarIcon Icon, string Word) GetClipboardFileBadge(IReadOnlyList<string> paths, IReadOnlyList<string>? folders)
	{
		if (paths.Count > 1)
		{
			return (Tint: _warningOrange, Icon: GlimbarIcon.Copy, Word: GlimbarLocalization.Translate("Files"));
		}
		ShelfItem shelfItem = GetClipboardFileInfo(paths[0], folders);
		if (shelfItem.IsDirectory)
		{
			return (Tint: new SKColor(byte.MaxValue, 196, 61), Icon: GlimbarIcon.Folder, Word: GlimbarLocalization.Translate("Folder"));
		}
		if (ClipboardCaptureFilter.IsImageFile(paths[0]))
		{
			return (Tint: _liveGreen, Icon: GlimbarIcon.Image, Word: GlimbarLocalization.Translate("Image"));
		}
		return (Tint: _warningOrange, Icon: IslandFileTypeStyles.GetIcon(shelfItem), Word: GlimbarLocalization.Translate("File"));
	}

	private ShelfItem GetClipboardFileInfo(string filePath, IReadOnlyList<string>? folders)
	{
		if (_shelfItemCache.TryGetValue(filePath, out ShelfItem? item))
		{
			return item;
		}
		string trimmedPath = filePath.TrimEnd(new char[2] { '\\', '/' });
		string fileName = Path.GetFileName(trimmedPath);
		item = new ShelfItem(filePath, (fileName.Length > 0) ? fileName : trimmedPath, Path.GetExtension(trimmedPath).TrimStart('.'), folders?.Contains(filePath) ?? false);
		if (_shelfItemCache.Count > 256)
		{
			_shelfItemCache.Clear();
		}
		_shelfItemCache[filePath] = item;
		return item;
	}

	private string DrawFileStack(SKCanvas canvas, SKRect bounds, SKRect bodyBounds, IReadOnlyList<string> paths, IReadOnlyList<string>? folders, Func<string, SKImage?>? thumbnail, float opacity)
	{
		string? parentPath = Path.GetDirectoryName(paths[0].TrimEnd(new char[2] { '\\', '/' }));
		string folderLabel;
		if (parentPath != null)
		{
			string folderName = Path.GetFileName(parentPath);
			folderLabel = string.IsNullOrEmpty(folderName) ? parentPath : folderName;
		}
		else
		{
			folderLabel = paths[0];
		}
		if (paths.Count == 1)
		{
			ShelfItem shelfItem = GetClipboardFileInfo(paths[0], folders);
			if (ClipboardCaptureFilter.IsImageFile(paths[0]))
			{
				DrawImageThumbnail(canvas, bounds, thumbnail?.Invoke(paths[0]), opacity);
				return shelfItem.Name;
			}
			DrawClipboardFileThumbnail(canvas, SKRect.Create(bodyBounds.Left, bodyBounds.Top, 30f, 30f), shelfItem, null, false, opacity);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
			string[] nameLines = WrapPreviewText(shelfItem.Name, _captionFont, bodyBounds.Width, 2);
			for (int line = 0; line < nameLines.Length; line++)
			{
				DrawText(canvas, nameLines[line], bodyBounds.Left, bodyBounds.Top + 46f + (float)line * 13f, SKTextAlign.Left, _captionFont, _textPaint);
			}
			return folderLabel;
		}
		for (int stackIndex = Math.Min(3, paths.Count) - 1; stackIndex >= 0; stackIndex--)
		{
			string filePath = paths[stackIndex];
			SKRect thumbnailBounds = SKRect.Create(bodyBounds.Left + 2f + (float)stackIndex * 18f, bodyBounds.Top + 1f, 28f, 28f);
			DrawClipboardFileThumbnail(canvas, thumbnailBounds, GetClipboardFileInfo(filePath, folders), ClipboardCaptureFilter.IsImageFile(filePath) ? thumbnail?.Invoke(filePath) : null, true, opacity);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, GlimbarLocalization.TranslateFormat("{0} files", paths.Count), bodyBounds.Left, bodyBounds.Top + 48f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(128, opacity);
		string previewNames = string.Join(", ", paths.Take(3).Select(path => GetClipboardFileInfo(path, folders).Name));
		DrawText(canvas, EllipsizeText(previewNames, _captionFont, bodyBounds.Width), bodyBounds.Left, bodyBounds.Top + 62f, SKTextAlign.Left, _captionFont, _textPaint);
		return folderLabel;
	}

	private void DrawClipboardFileThumbnail(SKCanvas canvas, SKRect bounds, ShelfItem item, SKImage? picture, bool stacked, float opacity)
	{
		float radius = ScaleByPanelFactor(7f);
		if (stacked)
		{
			_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.08f).WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(bounds, 2f, 2f), ScaleByPanelFactor(9f), _fillPaint);
		}
		if (picture != null)
		{
			canvas.Save();
			ClipRoundRect(canvas, bounds, radius);
			canvas.DrawImage(picture, GetAspectFillRect(picture, bounds), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			canvas.Restore();
			return;
		}
		var (startColor, endColor) = IslandFileTypeStyles.GetGradient(item);
		SKShader gradient = GetClipboardFileGradient(bounds, startColor.WithAlpha((byte)(255f * opacity)), endColor.WithAlpha((byte)(255f * opacity)));
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = gradient;
		DrawRoundRect(canvas, bounds, radius, _fillPaint);
		_fillPaint.Shader = null;
		IconPainter.DrawCenteredIcon(canvas, IslandFileTypeStyles.GetIcon(item), bounds.MidX, bounds.MidY, bounds.Width * 0.5f, SKColors.White.WithAlpha((byte)(240f * opacity)));
	}

	private void DrawImageThumbnail(SKCanvas canvas, SKRect bounds, SKImage? image, float opacity)
	{
		SKRect imageBounds = new SKRect(bounds.Left, bounds.Top + 22f, bounds.Right, bounds.Bottom - 18f);
		if (image == null)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(12f * opacity));
			canvas.DrawRect(imageBounds, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Image, imageBounds.MidX, imageBounds.MidY, 22f, GetForegroundColor().WithAlpha((byte)(96f * opacity)));
		}
		else
		{
			canvas.Save();
			canvas.ClipRect(imageBounds);
			canvas.DrawImage(image, GetAspectFillRect(image, imageBounds), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			canvas.Restore();
		}
	}
}
