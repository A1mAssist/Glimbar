using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public static class ClipboardCaptureFilter
{
	public static readonly IReadOnlyList<ClipFilter> All = Array.AsReadOnly<ClipFilter>(
	[
		ClipFilter.All,
		ClipFilter.Text,
		ClipFilter.Links,
		ClipFilter.Images,
		ClipFilter.Files,
		ClipFilter.Pinned,
		ClipFilter.Snippets
	]);

	private const int PreviewLabelMaxLength = 24;
	private const int ImageAddressMaxLength = 2048;

	private static readonly string[] _imageExtensions =
	[
		".png", ".jpg", ".jpeg", ".jfif", ".jpe", ".pjpeg", ".pjp", ".gif", ".webp",
		".heic", ".heif", ".bmp", ".dib", ".tif", ".tiff", ".svg", ".ico", ".avif", ".jxl"
	];

	private static bool MatchesFilter(ClipFilter filter, ClipType type, bool isImage, IReadOnlyList<string>? files, bool pinned)
	{
		bool hasFiles = files is { Count: > 0 };
		bool isTextEntry = !isImage && !hasFiles;
		return filter switch
		{
			ClipFilter.All => true,
			ClipFilter.Text => isTextEntry && type is ClipType.Text or ClipType.Colour or ClipType.Code,
			ClipFilter.Links => isTextEntry && type == ClipType.Link,
			ClipFilter.Images => isImage || (files is { Count: > 0 } && files.All(HasImageExtension)),
			ClipFilter.Files => hasFiles || (!isImage && type == ClipType.Path),
			ClipFilter.Pinned => pinned,
			_ => false
		};
	}

	// An image and its source address can arrive in the same clipboard update.
	private static bool ShouldPreferImage(string clipboardText)
	{
		string text = clipboardText.Trim();
		if (text.Length == 0)
			return true;
		if (text.Length > ImageAddressMaxLength || text.Contains('\n') || text.Contains(' '))
			return false;

		if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
			text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
			text.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ||
			text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
			return true;

		int suffix = text.IndexOfAny(['?', '#']);
		return HasImageExtension(suffix < 0 ? text : text[..suffix]);
	}

	private static bool HasImageExtension(string fileName) =>
		_imageExtensions.Any(extension => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

	private static string GetPreviewLabel(string snippet)
	{
		string firstLine = snippet.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.FirstOrDefault() ?? "";
		string label = string.Join(' ', firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
		return label.Length <= PreviewLabelMaxLength
			? label
			: label[..(PreviewLabelMaxLength - 1)].TrimEnd() + "…";
	}

	public static bool MatchesEntry(ClipFilter filter, ClipType type, bool isImage, IReadOnlyList<string>? files, bool pinned) =>
		MatchesFilter(filter, type, isImage, files, pinned);

	public static bool ShouldPreferImageOverText(string clipboardText) => ShouldPreferImage(clipboardText);

	public static bool IsImageFile(string fileName) => HasImageExtension(fileName);

	public static string BuildSnippetLabel(string snippet) => GetPreviewLabel(snippet);
}
