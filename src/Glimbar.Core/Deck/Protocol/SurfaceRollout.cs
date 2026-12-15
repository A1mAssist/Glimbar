using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Deck.Protocol;

public static class SurfaceRollout
{
	public sealed record SurfaceRolloutValue
	{
		public string Surface { get; set; }

		public SurfaceSafetyState State { get; set; }

		public bool Reverted { get; set; }

		public SurfaceRolloutValue(string surface, SurfaceSafetyState state, bool reverted)
		{
			this.Surface = surface;
			this.State = state;
			this.Reverted = reverted;

		}

		public void Deconstruct(out string surface, out SurfaceSafetyState state, out bool reverted)
		{
			surface = Surface;
			state = State;
			reverted = Reverted;
		}
	}

	public const string BlackSurface = "black";

	public static readonly TimeSpan TrialDuration = TimeSpan.FromSeconds(20L);

	public static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(5L);

	public const int CrashThreshold = 2;

	public static readonly TimeSpan RecentActivityWindow = TimeSpan.FromMinutes(3L);

	public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(1L);

	public static bool IsKnownSurface(string surfaceId)
	{
		if (surfaceId == "glass" || surfaceId == "candyglass" || surfaceId == "christmas" || surfaceId == "acrylic")
		{
			return true;
		}
		return false;
	}

	public static SurfaceRolloutValue Evaluate(SurfaceSafetyState state, string surfaceId, DateTimeOffset now)
	{
		if (!IsKnownSurface(surfaceId))
		{
			SurfaceSafetyState inactiveState = state with { };
			inactiveState.TrialSurface = "";
			inactiveState.TrialStartedAt = (DateTimeOffset?)null;
			inactiveState.RunningSince = (DateTimeOffset?)null;
			inactiveState.LastAliveAt = null;
			inactiveState.Crashes = Array.Empty<DateTimeOffset>();
			return new SurfaceRolloutValue(surfaceId, inactiveState, false);
		}
		bool hadActiveTrial = state.TrialSurface.Length > 0;
		bool hadRecentActivity = HasRecentActivity(state);
		List<DateTimeOffset> recentCrashes = (from crashedAt in state.Crashes
											  where crashedAt <= now && now - crashedAt <= CrashWindow
											  select crashedAt).ToList();
		if (hadActiveTrial | hadRecentActivity)
		{
			recentCrashes.Add(now);
		}
		if (hadActiveTrial || recentCrashes.Count >= 2)
		{
			string fallbackSurface = "black";
			SurfaceSafetyState revertedState = new SurfaceSafetyState();
			revertedState.RevertedFrom = surfaceId;
			return new SurfaceRolloutValue(fallbackSurface, revertedState, true);
		}
		SurfaceSafetyState runningState = state with { };
		runningState.TrialSurface = "";
		runningState.TrialStartedAt = (DateTimeOffset?)null;
		runningState.RunningSince = now;
		runningState.LastAliveAt = null;
		runningState.Crashes = recentCrashes;
		return new SurfaceRolloutValue(surfaceId, runningState, false);
	}

	public static SurfaceSafetyState ApplySurface(SurfaceSafetyState state, string surfaceId, DateTimeOffset now)
	{
		if (!IsKnownSurface(surfaceId))
		{
			SurfaceSafetyState inactiveState = state with { };
			inactiveState.TrialSurface = "";
			inactiveState.TrialStartedAt = (DateTimeOffset?)null;
			inactiveState.RunningSince = (DateTimeOffset?)null;
			inactiveState.LastAliveAt = null;
			inactiveState.Crashes = Array.Empty<DateTimeOffset>();
			return inactiveState;
		}
		SurfaceSafetyState trialState = state with { };
		trialState.TrialSurface = surfaceId;
		trialState.TrialStartedAt = now;
		trialState.RunningSince = state.RunningSince ?? now;
		trialState.RevertedFrom = "";
		return trialState;
	}

	public static SurfaceSafetyState ExpireActiveSurface(SurfaceSafetyState state, DateTimeOffset now)
	{
		if (state.TrialSurface.Length == 0)
		{
			return state;
		}
		DateTimeOffset? trialStart = state.TrialStartedAt;
		if (trialStart.HasValue)
		{
			DateTimeOffset startedAt = trialStart.GetValueOrDefault();
			if (now >= startedAt && now - startedAt < TrialDuration)
			{
				return state;
			}
		}
		SurfaceSafetyState completedTrial = state with { };
		completedTrial.TrialSurface = "";
		completedTrial.TrialStartedAt = (DateTimeOffset?)null;
		return completedTrial;
	}

	public static SurfaceSafetyState ExpirePendingSurface(SurfaceSafetyState state, DateTimeOffset now)
	{
		if (!state.RunningSince.HasValue)
		{
			return state;
		}
		DateTimeOffset? lastHeartbeat = state.LastAliveAt;
		if (lastHeartbeat.HasValue)
		{
			DateTimeOffset lastAliveAt = lastHeartbeat.GetValueOrDefault();
			if (now >= lastAliveAt && now - lastAliveAt < HeartbeatInterval)
			{
				return state;
			}
		}
		SurfaceSafetyState refreshedState = state with { };
		refreshedState.LastAliveAt = now;
		return refreshedState;
	}

	private static bool HasRecentActivity(SurfaceSafetyState state)
	{
		DateTimeOffset? runStart = state.RunningSince;
		if (runStart.HasValue)
		{
			DateTimeOffset startedAt = runStart.GetValueOrDefault();
			return (state.LastAliveAt ?? startedAt) - startedAt < RecentActivityWindow;
		}
		return false;
	}

	public static SurfaceSafetyState Reset(SurfaceSafetyState state)
	{
		SurfaceSafetyState resetState = state with { };
		resetState.TrialSurface = "";
		resetState.TrialStartedAt = (DateTimeOffset?)null;
		resetState.RunningSince = (DateTimeOffset?)null;
		resetState.LastAliveAt = null;
		return resetState;
	}

	public static SurfaceSafetyState ClearPending(SurfaceSafetyState state)
	{
		if (state.RevertedFrom.Length != 0)
		{
			SurfaceSafetyState clearedState = state with { };
			clearedState.RevertedFrom = "";
			return clearedState;
		}
		return state;
	}
}
