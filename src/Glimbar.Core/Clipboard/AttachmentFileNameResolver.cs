using System;
using System.IO;
using System.Text;

namespace Glimbar.Core.Clipboard;

public static class AttachmentFileNameResolver
{
	public static string BuildContentDisposition(string fileName) =>
		$"attachment; filename=\"{GetAsciiFileName(fileName)}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";

	public static string GetAsciiFileName(string fileName)
	{
		var ascii = new StringBuilder(fileName.Length);
		foreach (char character in fileName)
		{
			bool safe = character is >= ' ' and <= '~' and not ('"' or '\\');
			ascii.Append(safe ? character : '_');
		}

		string name = ascii.ToString();
		string extension = Path.GetExtension(name);
		string stem = name[..^extension.Length];
		if (stem.Trim('_', ' ', '.').Length > 0)
			return name;

		// A stem made entirely of placeholders still keeps a usable extension.
		return extension.Trim('_').Length > 1 ? "file" + extension : "file";
	}

	public static string GetContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
	{
		".jpg" or ".jpeg" => "image/jpeg",
		".png" => "image/png",
		".gif" => "image/gif",
		".bmp" => "image/bmp",
		".webp" => "image/webp",
		".heic" => "image/heic",
		".mp4" or ".m4v" => "video/mp4",
		".mov" => "video/quicktime",
		".mkv" => "video/x-matroska",
		".webm" => "video/webm",
		".mp3" => "audio/mpeg",
		".m4a" => "audio/mp4",
		".wav" => "audio/wav",
		".pdf" => "application/pdf",
		".zip" => "application/zip",
		".txt" => "text/plain; charset=utf-8",
		_ => "application/octet-stream"
	};

	// Original entry points used by the phone share server and named callers.
	public static string FormatContentDisposition(string fileName) => BuildContentDisposition(fileName);
	public static string GetAsciiFallbackName(string fileName) => GetAsciiFileName(fileName);
	public static string ResolveContentType(string fileName) => GetContentType(fileName);
}
