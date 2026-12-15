using System;
using System.Collections.Generic;
using Glimbar.Core.Rules;

namespace Glimbar.Core.Security;

public sealed class ProcessRuleSet
{
	public static readonly ProcessRuleSet Empty = new ProcessRuleSet(Array.Empty<(string?, RuleBehaviour)>());

	private readonly Dictionary<string, RuleBehaviour> _rulesByProcess = new Dictionary<string, RuleBehaviour>(StringComparer.Ordinal);

	private string? _lastLookupKey;

	private RuleBehaviour? _lastLookupValue;

	public ProcessRuleSet(IEnumerable<(string? Process, RuleBehaviour Behaviour)> rules)
	{
		foreach (var rule in rules)
		{
			string normalizedName = ProcessNameMatcher.NormalizeProcessName(rule.Process);
			if (normalizedName.Length > 0)
			{
				_rulesByProcess.TryAdd(normalizedName, rule.Behaviour);
			}
		}
	}

	public int GetRuleCount()
	{
		return _rulesByProcess.Count;
	}

	public RuleBehaviour? Lookup(string? processName)
	{
		if (string.IsNullOrEmpty(processName) || _rulesByProcess.Count == 0)
		{
			return null;
		}
		if (string.Equals(processName, _lastLookupKey, StringComparison.Ordinal))
		{
			return _lastLookupValue;
		}
		_lastLookupKey = processName;
		_lastLookupValue = (_rulesByProcess.TryGetValue(ProcessNameMatcher.NormalizeProcessName(processName), out var value) ? new RuleBehaviour?(value) : ((RuleBehaviour?)null));
		return _lastLookupValue;
	}

	public RuleBehaviour? LookupForScreen(ScreenApps apps)
	{
		if (_rulesByProcess.Count == 0)
		{
			return null;
		}
		if (apps.ActiveHere)
		{
			RuleBehaviour? ruleBehaviour = Lookup(apps.ProcessName);
			if (ruleBehaviour.HasValue)
			{
				return ruleBehaviour.GetValueOrDefault();
			}
			if (apps.ActiveIsGame)
			{
				return null;
			}
		}
		return Lookup(apps.OtherProcessName);
	}
}
