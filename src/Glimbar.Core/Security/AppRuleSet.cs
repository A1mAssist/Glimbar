using System;
using System.Collections.Generic;
using Glimbar.Core.Rules;

namespace Glimbar.Core.Security;

/// <summary>The window and display facts a per-app rule can match.</summary>
public readonly record struct AppRuleTarget(
	string? ProcessName = "",
	string? ExecutablePath = "",
	string? Publisher = "",
	string? WindowClass = "",
	string? MonitorId = "");

/// <summary>One app rule with optional narrowing criteria.</summary>
public readonly record struct AppRuleCriteria(
	string? Process,
	RuleBehaviour Behaviour,
	string? ExecutablePath = "",
	string? Publisher = "",
	string? WindowClass = "",
	string? MonitorId = "");

/// <summary>
/// Matches app rules by process, executable path, publisher, window class and display.
/// A rule matches when every criterion it sets matches; the most specific rule wins.
/// </summary>
public sealed class AppRuleSet
{
	public static readonly AppRuleSet Empty = new(Array.Empty<AppRuleCriteria>());

	private readonly Rule[] _rules;

	public AppRuleSet(IEnumerable<AppRuleCriteria> rules)
	{
		var parsed = new List<Rule>();
		foreach (AppRuleCriteria criteria in rules)
		{
			string process = ProcessNameMatcher.NormalizeProcessName(criteria.Process);
			string executablePath = NormalizeExecutablePath(criteria.ExecutablePath);
			string publisher = NormalizeText(criteria.Publisher);
			string windowClass = NormalizeText(criteria.WindowClass);
			string monitorId = NormalizeMonitorId(criteria.MonitorId);
			int specificity = (process.Length > 0 ? 1 : 0) + (executablePath.Length > 0 ? 1 : 0)
				+ (publisher.Length > 0 ? 1 : 0) + (windowClass.Length > 0 ? 1 : 0) + (monitorId.Length > 0 ? 1 : 0);
			if (specificity == 0)
				continue;
			parsed.Add(new Rule(process, executablePath, publisher, windowClass, monitorId, criteria.Behaviour, specificity));
		}
		_rules = parsed.ToArray();
	}

	public int GetRuleCount() => _rules.Length;

	public RuleBehaviour? Lookup(in AppRuleTarget target)
	{
		if (_rules.Length == 0)
			return null;
		string process = ProcessNameMatcher.NormalizeProcessName(target.ProcessName);
		string executablePath = NormalizeExecutablePath(target.ExecutablePath);
		string publisher = NormalizeText(target.Publisher);
		string windowClass = NormalizeText(target.WindowClass);
		string monitorId = NormalizeMonitorId(target.MonitorId);
		int bestSpecificity = -1;
		RuleBehaviour? best = null;
		foreach (Rule rule in _rules)
		{
			if (!Matches(rule, process, executablePath, publisher, windowClass, monitorId)
				|| rule.Specificity <= bestSpecificity)
				continue;
			bestSpecificity = rule.Specificity;
			best = rule.Behaviour;
		}
		return best;
	}

	public RuleBehaviour? LookupForScreen(ScreenApps apps, in AppRuleTarget active, in AppRuleTarget fallback)
	{
		if (_rules.Length == 0)
			return null;
		if (apps.ActiveHere)
		{
			RuleBehaviour? activeRule = Lookup(active);
			if (activeRule.HasValue)
				return activeRule.Value;
			if (apps.ActiveIsGame)
				return null;
		}
		return Lookup(fallback);
	}

	public static string NormalizeExecutablePath(string? input)
	{
		string path = NormalizeText(input).Trim('"');
		return path.Replace('/', '\\');
	}

	public static string NormalizeMonitorId(string? input)
	{
		string monitor = NormalizeText(input);
		if (monitor.StartsWith("\\\\.\\", StringComparison.Ordinal))
			monitor = monitor[4..];
		return monitor;
	}

	private static string NormalizeText(string? input) =>
		string.IsNullOrWhiteSpace(input) ? "" : input.Trim().ToLowerInvariant();

	private static bool Matches(Rule rule, string process, string executablePath, string publisher, string windowClass, string monitorId) =>
		(rule.Process.Length == 0 || rule.Process == process)
		&& (rule.ExecutablePath.Length == 0 || rule.ExecutablePath == executablePath)
		&& (rule.Publisher.Length == 0 || publisher.Contains(rule.Publisher, StringComparison.Ordinal))
		&& (rule.WindowClass.Length == 0 || rule.WindowClass == windowClass)
		&& (rule.MonitorId.Length == 0 || rule.MonitorId == monitorId);

	private sealed record Rule(string Process, string ExecutablePath, string Publisher, string WindowClass,
		string MonitorId, RuleBehaviour Behaviour, int Specificity);
}
