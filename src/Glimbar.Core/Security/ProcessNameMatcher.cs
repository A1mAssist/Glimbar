using System;
using System.Collections.Generic;
using Glimbar.Core.Rules;

namespace Glimbar.Core.Security;

public static class ProcessNameMatcher
{
	public static string NormalizeProcessName(string? input)
	{
		if (string.IsNullOrWhiteSpace(input))
		{
			return "";
		}
		string name = input.Trim();
		int lastSeparator = name.LastIndexOfAny(new char[2] { '\\', '/' });
		if (lastSeparator >= 0)
		{
			name = name.Substring(lastSeparator + 1);
		}
		if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			name = name.Substring(0, name.Length - 4);
		}
		return name.ToLowerInvariant();
	}

	public static RuleBehaviour? MatchRule(IEnumerable<(string? Process, RuleBehaviour Behaviour)> rules, string processName)
	{
		if (string.IsNullOrEmpty(processName))
		{
			return null;
		}
		string normalizedName = NormalizeProcessName(processName);
		if (normalizedName.Length == 0)
		{
			return null;
		}
		foreach (var (ruleProcess, behaviour) in rules)
		{
			if (NormalizeProcessName(ruleProcess) == normalizedName)
			{
				return behaviour;
			}
		}
		return null;
	}
}
