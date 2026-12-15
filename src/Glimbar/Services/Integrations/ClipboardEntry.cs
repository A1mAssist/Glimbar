using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

public sealed record ClipboardEntry
{
	public string Text { get; set; }

	public string Preview { get; set; }

	public DateTimeOffset At { get; set; }

	public bool Pinned { get; set; }

	public string? ImagePath { get; set; }

	public int Width { get; set; }

	public int Height { get; set; }

	public IReadOnlyList<string>? Files { get; set; }

	public IReadOnlyList<string>? Folders { get; set; }

	public string? PicturePath
	{
		get
		{
			if (ImagePath is { } imagePath)
			{
				return imagePath;
			}
			return Files is [var path] && ClipboardCaptureFilter.IsImageFile(path) ? path : null;
		}
	}

	public ClipboardEntry(string text, string preview, DateTimeOffset at, bool pinned = false, string? imagePath = null, int width = 0, int height = 0, IReadOnlyList<string>? files = null, IReadOnlyList<string>? folders = null)
	{
		this.Text = text;
		this.Preview = preview;
		this.At = at;
		this.Pinned = pinned;
		this.ImagePath = imagePath;
		this.Width = width;
		this.Height = height;
		this.Files = files;
		this.Folders = folders;
	}

	public bool IsImage => ImagePath != null;

	public bool IsFiles => Files is { Count: > 0 };

	public void Deconstruct(
		out string text,
		out string preview,
		out DateTimeOffset at,
		out bool pinned,
		out string? imagePath,
		out int width,
		out int height,
		out IReadOnlyList<string>? files,
		out IReadOnlyList<string>? folders)
	{
		text = Text;
		preview = Preview;
		at = At;
		pinned = Pinned;
		imagePath = ImagePath;
		width = Width;
		height = Height;
		files = Files;
		folders = Folders;
	}
}
