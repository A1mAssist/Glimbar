using System;

namespace Glimbar.Core.Media.Lyrics;

public sealed record LyricLine
{
	public TimeSpan At { get; set; }

	public string Text { get; set; }

	public LyricLine(TimeSpan at, string text)
	{
		this.At = at;
		this.Text = text;

	}

	public void Deconstruct(out TimeSpan at, out string text)
	{
		at = At;
		text = Text;
	}
}
