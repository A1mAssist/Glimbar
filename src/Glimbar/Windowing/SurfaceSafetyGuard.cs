using System;
using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal static class SurfaceSafetyGuard
{
	private static readonly object _gate = new object();

	private static SurfaceSafetyState _state = new SurfaceSafetyState();

	private static volatile bool _recoveryPending;

	private static long _nextHeartbeatMs;

	private static string StateFilePath => Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "surface-safety.json");

	public static AppSettings ApplyRolloutRecovery(AppSettings settings)
	{
		lock (_gate)
		{
			_state = LoadState();
			var rollout = SurfaceRollout.Evaluate(_state, settings.SafetySurface, DateTimeOffset.Now);
			_state = rollout.State;
			_recoveryPending = false;
			_nextHeartbeatMs = 0L;
			SaveState(_state);
			if (!rollout.Reverted)
			{
				return settings;
			}
			AppLogger.Log($"Surface: the app died on '{settings.SafetySurface}'; disabling glass surfaces.");
			AppSettings appSettings = Recover(settings, rollout.Surface);
			appSettings.Save();
			return appSettings;
		}
	}

	internal static AppSettings Recover(AppSettings settings, string fallback)
	{
		var result = settings with { ScheduleAppearance = false };
		if (SurfaceRollout.IsKnownSurface(settings.TaskbarSurface)) result.TaskbarSurface = "inherit";
		if (!SurfaceRollout.IsKnownSurface(settings.Surface)) return result;
		result.Surface = fallback;
		if (ThemePalette.GetMatchingAccentKey(settings.Surface) is { } accent && settings.Accent == accent)
			result.Accent = ThemePalette.DefaultAccentKey;
		return result;
	}

	internal static void TrackChange(AppSettings before, AppSettings after)
	{
		if (before.SafetySurface == after.SafetySurface && (before.TaskbarSurface == after.TaskbarSurface ||
			!after.CustomTaskbar || !SurfaceRollout.IsKnownSurface(after.TaskbarSurface))) return;
		lock (_gate)
		{
			_state = SurfaceRollout.ApplySurface(_state, after.SafetySurface, DateTimeOffset.Now);
			_recoveryPending = _state.TrialSurface.Length > 0;
			SaveState(_state);
		}
	}

	public static void UpdateHeartbeat()
	{
		long tickCount = Environment.TickCount64;
		if (!_recoveryPending && tickCount < _nextHeartbeatMs)
		{
			return;
		}
		lock (_gate)
		{
			DateTimeOffset now = DateTimeOffset.Now;
			SurfaceSafetyState next = (_recoveryPending ? SurfaceRollout.ExpireActiveSurface(_state, now) : _state);
			next = SurfaceRollout.ExpirePendingSurface(next, now);
			_nextHeartbeatMs = tickCount + (long)SurfaceRollout.HeartbeatInterval.TotalMilliseconds;
			if (!ReferenceEquals(next, _state))
			{
				_state = next;
				_recoveryPending = _state.TrialSurface.Length > 0;
				SaveState(_state);
			}
		}
	}

	public static void ResetRollout()
	{
		lock (_gate)
		{
			_state = SurfaceRollout.Reset(_state);
			_recoveryPending = false;
			_nextHeartbeatMs = long.MaxValue;
			SaveState(_state);
		}
	}

	public static string? ConsumeLastFailure()
	{
		lock (_gate)
		{
			if (_state.RevertedFrom.Length == 0)
			{
				return null;
			}
			string result = _state.RevertedFrom;
			_state = SurfaceRollout.ClearPending(_state);
			SaveState(_state);
			return result;
		}
	}

	private static SurfaceSafetyState LoadState()
	{
		try
		{
			if (File.Exists(StateFilePath))
			{
				return JsonSerializer.Deserialize(File.ReadAllText(StateFilePath), RecoveryStateJsonContext.Default.SurfaceSafetyState) ?? new SurfaceSafetyState();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Surface safety file unreadable, starting clean: " + exception.Message);
		}
		return new SurfaceSafetyState();
	}

	private static void SaveState(SurfaceSafetyState state)
	{
		try
		{
			Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
			string temporaryPath = StateFilePath + ".tmp";
			File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state, RecoveryStateJsonContext.Default.SurfaceSafetyState));
			File.Move(temporaryPath, StateFilePath, overwrite: true);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Surface safety file not saved: " + exception.Message);
		}
	}
}
