using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public sealed record LyricSheet
{
	public IReadOnlyList<LyricLine> Lines { get; set; }

	public bool Synced { get; set; }

	public LyricSheet(IReadOnlyList<LyricLine> lines, bool synced)
	{
		this.Lines = lines;
		this.Synced = synced;

	}

	public int FindLineIndex(TimeSpan position)
	{
		if (!Synced || Lines.Count == 0)
		{
			return -1;
		}
		int low = 0;
		int high = Lines.Count - 1;
		int lineIndex = -1;
		while (low <= high)
		{
			int middle = (low + high) / 2;
			if (Lines[middle].At <= position)
			{
				lineIndex = middle;
				low = middle + 1;
			}
			else
			{
				high = middle - 1;
			}
		}
		return lineIndex;
	}

	public void Deconstruct(out IReadOnlyList<LyricLine> lines, out bool synced)
	{
		lines = Lines;
		synced = Synced;
	}
}
