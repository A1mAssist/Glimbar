using System;
using System.Collections.Generic;

namespace Glimbar.Core.Protocol;

internal static class AgentHookText
{
	internal static List<(int Start, int EndExclusive)>? FindMarkerLines(string text, string marker)
	{
		var lines = new List<(int Start, int EndExclusive)>();
		int search = 0;
		while (true)
		{
			int index = text.IndexOf(marker, search, StringComparison.Ordinal);
			if (index < 0)
				return lines;
			search = index + marker.Length;
			bool lineStart = index == 0 || text[index - 1] == '\n' || (index == 1 && text[0] == '\uFEFF');
			int lineEnd = text.IndexOf('\n', index);
			int contentEnd = lineEnd < 0 ? text.Length : lineEnd;
			if (contentEnd > index && text[contentEnd - 1] == '\r')
				contentEnd--;
			if (!lineStart || text[index..contentEnd].TrimEnd() != marker)
				return null;
			lines.Add((index, lineEnd < 0 ? text.Length : lineEnd + 1));
		}
	}
}
