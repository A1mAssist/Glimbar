using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static LucideIcon GetFileTypeIcon(ShelfItem item) => GetFileTypeStyle(item).Icon;

	private static (SKColor From, SKColor To) GetFileTypeGradient(ShelfItem item)
	{
		var style = GetFileTypeStyle(item);
		return (style.From, style.To);
	}

	private static (LucideIcon Icon, SKColor From, SKColor To) GetFileTypeStyle(ShelfItem item)
	{
		if (item.IsDirectory)
		{
			return (LucideIcon.Folder, new SKColor(255, 196, 61), new SKColor(255, 138, 0));
		}

		return item.Extension.ToLowerInvariant() switch
		{
			"jpg" or "jpeg" or "jpe" or "jfif" or "png" or "gif" or "bmp" or
			"tif" or "tiff" or "webp" or "heic" or "svg" or "psd" =>
				(LucideIcon.Image, new SKColor(255, 159, 10), new SKColor(255, 45, 85)),
			"mp4" or "mov" or "mkv" or "m4v" or "avi" or "webm" =>
				(LucideIcon.Video, new SKColor(94, 92, 230), new SKColor(10, 132, 255)),
			"mp3" or "wav" or "m4a" or "aac" or "flac" or "ogg" =>
				(LucideIcon.Music, new SKColor(255, 55, 95), new SKColor(191, 90, 242)),
			"pdf" =>
				(LucideIcon.File, new SKColor(229, 57, 53), new SKColor(194, 24, 91)),
			"zip" or "rar" or "7z" or "tar" or "gz" =>
				(LucideIcon.File, new SKColor(201, 139, 46), new SKColor(141, 90, 30)),
			"doc" or "docx" or "rtf" or "txt" or "md" =>
				(LucideIcon.File, new SKColor(43, 124, 233), new SKColor(26, 79, 160)),
			"xls" or "xlsx" or "csv" =>
				(LucideIcon.File, new SKColor(33, 163, 102), new SKColor(16, 107, 65)),
			"ppt" or "pptx" or "key" =>
				(LucideIcon.File, new SKColor(240, 106, 42), new SKColor(194, 59, 22)),
			"cs" or "js" or "ts" or "py" or "ps1" or "html" or "css" or "json" or "xml" =>
				(LucideIcon.File, new SKColor(48, 176, 106), new SKColor(29, 122, 72)),
			_ => (LucideIcon.File, new SKColor(122, 130, 146), new SKColor(74, 80, 92))
		};
	}
}
