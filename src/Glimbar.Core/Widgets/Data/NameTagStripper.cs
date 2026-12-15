using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class NameTagStripper
{
	public const char TagSeparator = '@';

	public static string StripTag(string name)
	{
		int separator = name.IndexOf(TagSeparator);
		return separator < 0 ? name : name[..separator];
	}

	public static string MakeUnique(IEnumerable<string> names, string name)
	{
		HashSet<string> matching = names.Where(candidate => StripTag(candidate) == name).ToHashSet(StringComparer.Ordinal);
		string unique = name;
		for (int suffix = 2; matching.Contains(unique); suffix++)
		{
			unique = $"{name}{TagSeparator}{suffix}";
		}
		return unique;
	}
}
