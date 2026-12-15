using System;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public sealed record CaptureItem
{
	public string Path { get; set; }

	public CaptureKind Kind { get; set; }

	public DateTime Taken { get; set; }

	public CaptureItem(string path, CaptureKind kind, DateTime taken)
	{
		this.Path = path;
		this.Kind = kind;
		this.Taken = taken;

	}

	public bool IsVideo => Kind == CaptureKind.Recording;

	public void Deconstruct(out string path, out CaptureKind kind, out DateTime taken)
	{
		path = Path;
		kind = Kind;
		taken = Taken;
	}
}
