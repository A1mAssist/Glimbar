using System;
using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public static class WallpaperStartResult
{
	public sealed record WallpaperStartResultValue
	{
		public WallpaperSafetyState State { get; set; }

		public WallpaperRecovery Recovery { get; set; }

		public WallpaperStartResultValue(WallpaperSafetyState state, WallpaperRecovery recovery)
		{
			this.State = state;
			this.Recovery = recovery;

		}

		public void Deconstruct(out WallpaperSafetyState state, out WallpaperRecovery recovery)
		{
			state = State;
			recovery = Recovery;
		}
	}

	public static readonly TimeSpan StaleStartTimeout = TimeSpan.FromSeconds(30L);

	private const int _nvidiaVendorId = 4318;

	public static WallpaperStartResultValue BeginStart(WallpaperSafetyState state, bool videoEnabled)
	{
		if (!state.PlayingSince.HasValue)
		{
			return new WallpaperStartResultValue(state, WallpaperRecovery.None);
		}
		WallpaperSafetyState recoveredState = ClearRecovery(state);
		if (!videoEnabled)
		{
			return new WallpaperStartResultValue(recoveredState, WallpaperRecovery.None);
		}
		if (!state.PlayedBgra)
		{
			WallpaperSafetyState compatibilityState = recoveredState with { };
			compatibilityState.KeepBgra = true;
			return new WallpaperStartResultValue(compatibilityState, WallpaperRecovery.KeepBgra);
		}
		return new WallpaperStartResultValue(recoveredState, WallpaperRecovery.TurnOff);
	}

	public static WallpaperSafetyState EnsureStartRecorded(WallpaperSafetyState state, DateTimeOffset startedAt, bool keepBgra)
	{
		if (state.PlayingSince.HasValue)
		{
			return state;
		}
		WallpaperSafetyState wallpaperSafetyState = state with { };
		wallpaperSafetyState.PlayingSince = startedAt;
		wallpaperSafetyState.PlayedBgra = keepBgra;
		return wallpaperSafetyState;
	}

	public static WallpaperSafetyState WithKeepBgra(WallpaperSafetyState state, bool keepBgra)
	{
		if (!state.PlayingSince.HasValue || state.PlayedBgra == keepBgra)
		{
			return state;
		}
		WallpaperSafetyState wallpaperSafetyState = state with { };
		wallpaperSafetyState.PlayedBgra = keepBgra;
		return wallpaperSafetyState;
	}

	public static WallpaperSafetyState ExpireIfStale(WallpaperSafetyState state, DateTimeOffset now)
	{
		DateTimeOffset? playbackStart = state.PlayingSince;
		if (playbackStart.HasValue)
		{
			DateTimeOffset startedAt = playbackStart.GetValueOrDefault();
			if (now - startedAt >= StaleStartTimeout || now < startedAt)
			{
				return ClearRecovery(state);
			}
		}
		return state;
	}

	public static WallpaperSafetyState ClearRecovery(WallpaperSafetyState state)
	{
		if (state.PlayingSince.HasValue)
		{
			WallpaperSafetyState wallpaperSafetyState = state with { };
			wallpaperSafetyState.PlayingSince = null;
			wallpaperSafetyState.PlayedBgra = false;
			return wallpaperSafetyState;
		}
		return state;
	}

	public static bool ShouldKeepBgraFrames(int vendorId, bool instantReplayEnabled)
	{
		return (vendorId == 4318) & instantReplayEnabled;
	}
}
