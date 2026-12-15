using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public sealed class EncodeAppTracker
{
	public record struct EncodeAppTrackerValue(string App, int ProcessId, long EncodeTime);

	public static readonly TimeSpan RecentEncodeWindow = TimeSpan.FromSeconds(10L);

	private static readonly HashSet<string> _discordProcesses = new HashSet<string>(StringComparer.Ordinal)
	{
		"discord",
		"discordptb",
		"discordcanary",
		"discorddevelopment"
	};

	private readonly Dictionary<int, (string App, long Time, long LastEncoded)> _sessions = new Dictionary<int, (string, long, long)>();

	private readonly Dictionary<string, long> _seenProcesses = new Dictionary<string, long>(StringComparer.Ordinal);

	public int GetTrackedSessionCount()
	{
		return _sessions.Count;
	}

	public static bool IsDiscordProcess(string processName)
	{
		return _discordProcesses.Contains(SensorActivityReader.NormalizeProcessName(processName));
	}

	public static IReadOnlyList<string> FilterDiscordProcesses(IReadOnlyList<string> processNames)
	{
		return SensorActivityReader.DistinctProcesses(processNames.Where(IsDiscordProcess));
	}

	public IReadOnlyList<string> GetEncodedApps(IEnumerable<EncodeAppTrackerValue> sessions, IReadOnlyCollection<string> runningProcesses, long nowTicks)
	{
		var discordSessions = sessions
			.Where(session => IsDiscordProcess(session.App) && session.EncodeTime >= 0)
			.DistinctBy(session => session.ProcessId)
			.ToArray();
		var currentSessions = new Dictionary<int, (string App, long Time, long LastEncoded)>();
		foreach (var session in discordSessions)
		{
			string app = SensorActivityReader.NormalizeProcessName(session.App);
			long lastEncoded = long.MinValue;
			if (_sessions.TryGetValue(session.ProcessId, out var previous) && previous.App == app && session.EncodeTime >= previous.Time)
			{
				lastEncoded = session.EncodeTime > previous.Time ? nowTicks : previous.LastEncoded;
			}
			currentSessions[session.ProcessId] = (app, session.EncodeTime, lastEncoded);
		}
		_sessions.Clear();
		foreach (var (processId, session) in currentSessions)
		{
			_sessions[processId] = session;
		}
		long cutoff = nowTicks - RecentEncodeWindow.Ticks;
		foreach (string process in runningProcesses.Select(SensorActivityReader.NormalizeProcessName).Where(name => name.Length > 0))
		{
			_seenProcesses[process] = nowTicks;
		}
		string[] expiredProcesses = _seenProcesses.Where(entry => entry.Value < cutoff).Select(entry => entry.Key).ToArray();
		foreach (string process in expiredProcesses)
		{
			_seenProcesses.Remove(process);
		}
		return SensorActivityReader.DistinctProcesses(discordSessions
			.Where(session =>
			{
				long lastEncoded = currentSessions[session.ProcessId].LastEncoded;
				return lastEncoded != long.MinValue && lastEncoded >= cutoff;
			})
			.Select(session => session.App)
			.Where(app => !_seenProcesses.ContainsKey(SensorActivityReader.NormalizeProcessName(app))));
	}
}
