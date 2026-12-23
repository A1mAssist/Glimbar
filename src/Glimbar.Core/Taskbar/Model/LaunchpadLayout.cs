using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Glimbar.Core.Taskbar.Model;

public static class LaunchpadLayout
{
	public static IReadOnlyList<string> Merge(IReadOnlyList<string> saved, IReadOnlyList<string> available)
	{
		var remaining = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string path in available)
		{
			if (!string.IsNullOrWhiteSpace(path) && !StartFolder.HasFolderPrefix(path))
				remaining.TryAdd(path, path);
		}

		var result = new List<string>(remaining.Count);
		foreach (string entry in saved)
		{
			if (string.IsNullOrWhiteSpace(entry))
				continue;
			if (StartFolder.ParseEntry(entry) is not { } folder)
			{
				if (remaining.Remove(entry, out string? path))
					result.Add(path);
				continue;
			}

			var children = new List<string>(folder.Apps.Count);
			foreach (string child in folder.Apps)
			{
				if (remaining.Remove(child, out string? path))
					children.Add(path);
			}
			if (children.Count == 1)
				result.Add(children[0]);
			else if (children.Count > 1)
				result.Add((folder with { Apps = children }).EncodeEntry());
		}
		foreach (string path in available)
		{
			if (!string.IsNullOrWhiteSpace(path) && remaining.Remove(path))
				result.Add(path);
		}
		return result;
	}

	public static IReadOnlyList<string> Move(IReadOnlyList<string> items, int from, int to) =>
		TaskbarSlotSorter.MoveItem(items, from, to);

	public static IReadOnlyList<string> Search(IReadOnlyList<string> items, IReadOnlyDictionary<string, string> names, string query)
	{
		query = query.Trim();
		if (query.Length == 0)
			return items;

		var paths = items.SelectMany(PinnedFolderLayout.ExpandPin).Where(names.ContainsKey).ToArray();
		if (!query.Any(char.IsLetterOrDigit))
			return paths.Where(path => AppNameMatcher.ContainsIgnoreCase(names[path], query)).ToArray();

		var matches = AppNameMatcher.SearchByRelevance(paths, path => names[path], query, path => path);
		string key = string.Concat(query.Where(c => !char.IsWhiteSpace(c)));
		if (key.Length < AppNameMatcher.MinAcronymLength || !key.All(char.IsAsciiLetterOrDigit))
			return matches.ToArray();

		// An exact initialism (wx → 微信) beats an executable prefix (WXWork.exe).
		List<string> exact = [], partial = [];
		foreach (string path in paths)
		{
			string initials = ChineseInitials(names[path]);
			if (initials.Equals(key, StringComparison.OrdinalIgnoreCase))
				exact.Add(path);
			else if (initials.Contains(key, StringComparison.OrdinalIgnoreCase))
				partial.Add(path);
		}
		return exact.Concat(matches).Concat(partial).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
	}

	private static string ChineseInitials(string name)
	{
		if (!name.Any(c => c >= '\u3400'))
			return "";
		// shortcut: use the existing Chinese sort initials, add a pronunciation dictionary only for full pinyin.
		var initials = new StringBuilder();
		foreach (Rune rune in name.EnumerateRunes())
		{
			string initial = Rune.IsDigit(rune) ? rune.ToString() : StartMenuAppAlphabet.GetInitial(rune.ToString());
			if (initial != "#")
				initials.Append(initial);
		}
		return initials.ToString();
	}
}
