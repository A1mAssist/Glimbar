using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public sealed class KnownAppRegistry
{
	public static readonly TimeSpan SessionWindow = TimeSpan.FromSeconds(30L);

	private readonly Dictionary<string, long> _knownApps = new Dictionary<string, long>(StringComparer.Ordinal);

	private readonly HashSet<(string App, long Start)> _activeSessions = new HashSet<(string, long)>();

	public int GetActiveSessionCount()
	{
		return _activeSessions.Count;
	}

	public void UpdateRunningApps(IEnumerable<string> processNames, long nowTicks)
	{
		HashSet<string> runningApps = (from normalizedName in processNames.Select(SensorActivityReader.NormalizeProcessName)
									   where normalizedName.Length > 0
									   select normalizedName).ToHashSet(StringComparer.Ordinal);
		string[] stoppedApps = _knownApps.Keys.Where((string app) => !runningApps.Contains(app)).ToArray();
		foreach (string stoppedApp in stoppedApps)
		{
			_knownApps.Remove(stoppedApp);
		}
		foreach (string app in runningApps)
		{
			_knownApps.TryAdd(app, nowTicks);
		}
	}

	public bool ObserveSession(string processName, long nowTicks)
	{
		string normalizedName = SensorActivityReader.NormalizeProcessName(processName);
		if (normalizedName.Length == 0)
		{
			return true;
		}
		bool isKnown = _knownApps.TryGetValue(normalizedName, out var firstSeenTicks);
		if (isKnown && nowTicks >= firstSeenTicks - SessionWindow.Ticks)
		{
			_activeSessions.Add((normalizedName, nowTicks));
		}
		if (!isKnown)
		{
			return !_activeSessions.Contains((normalizedName, nowTicks));
		}
		return true;
	}

	public void ReconcileSessions(IEnumerable<(string Id, long Start)> started)
	{
		if (_activeSessions.Count != 0)
		{
			HashSet<(string, long Start)> entries = started.Select(((string Id, long Start) startedSession) => (SensorActivityReader.NormalizeProcessName(startedSession.Id), Start: startedSession.Start)).ToHashSet();
			_activeSessions.RemoveWhere(((string App, long Start) session) => !entries.Contains(session));
		}
	}
}
