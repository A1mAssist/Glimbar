using System;
using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;

namespace Glimbar.Windowing;

internal static class WallpaperSafetyGuard
{
	private static readonly object _gate = new();
	private static WallpaperSafetyState _state = new();
	private static volatile bool _startupPending;

	private static string StateFilePath => Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "wallpaper-safety.json");

	public static bool DisabledAfterCrash { get; private set; }

	public static bool ShouldPreferBgra()
	{
		lock (_gate)
		{
			return _state.KeepBgra;
		}
	}

	public static AppSettings ApplySafetyRecovery(AppSettings settings)
	{
		lock (_gate)
		{
			bool videoEnabled = settings.LiveWallpaper && settings.LiveWallpaperFile.Length > 0;
			var (state, recovery) = WallpaperStartResult.BeginStart(LoadState(), videoEnabled);
			_state = state;
			_startupPending = false;
			if (recovery == WallpaperRecovery.None)
			{
				return settings;
			}

			SaveState(state);
			if (recovery == WallpaperRecovery.KeepBgra)
			{
				AppLogger.Log("Live wallpaper: the last run died as it began to play NV12 frames; BGRA frames on this PC from now on");
				return settings;
			}

			AppLogger.Log("Live wallpaper: the last run died as it began to play, BGRA frames too; the live wallpaper is turned off");
			DisabledAfterCrash = true;
			var recoveredSettings = settings with { LiveWallpaper = false };
			recoveredSettings.Save();
			return recoveredSettings;
		}
	}

	public static void RecordPlaybackStart(bool preferBgra)
	{
		if (_startupPending)
		{
			return;
		}
		lock (_gate)
		{
			SaveIfChanged(WallpaperStartResult.EnsureStartRecorded(_state, DateTimeOffset.Now, keepBgra: preferBgra));
		}
	}

	public static void RecordPlaybackFormat(bool usesBgra)
	{
		if (!_startupPending)
		{
			return;
		}
		lock (_gate)
		{
			// The caller reports the decoder's actual format. Keep watching until playback is stable.
			SaveIfChanged(WallpaperStartResult.WithKeepBgra(_state, keepBgra: usesBgra));
		}
	}

	public static void ExpireStalePlaybackStart()
	{
		if (!_startupPending)
		{
			return;
		}
		lock (_gate)
		{
			SaveIfChanged(WallpaperStartResult.ExpireIfStale(_state, DateTimeOffset.Now));
		}
	}

	public static void ClearRecovery()
	{
		if (!_startupPending)
		{
			return;
		}
		lock (_gate)
		{
			SaveIfChanged(WallpaperStartResult.ClearRecovery(_state));
		}
	}

	private static void SaveIfChanged(WallpaperSafetyState state)
	{
		if (ReferenceEquals(state, _state))
		{
			return;
		}
		_state = state;
		_startupPending = state.PlayingSince.HasValue;
		SaveState(state);
	}

	private static WallpaperSafetyState LoadState()
	{
		try
		{
			string path = StateFilePath;
			if (File.Exists(path))
			{
				return JsonSerializer.Deserialize(File.ReadAllText(path), RecoveryStateJsonContext.Default.WallpaperSafetyState) ?? new();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Wallpaper safety file unreadable, starting clean: {exception.Message}");
		}
		return new WallpaperSafetyState();
	}

	private static void SaveState(WallpaperSafetyState state)
	{
		try
		{
			Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
			string path = StateFilePath;
			string temporaryPath = path + ".tmp";
			File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state, RecoveryStateJsonContext.Default.WallpaperSafetyState));
			File.Move(temporaryPath, path, overwrite: true);
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Wallpaper safety file not saved: {exception.Message}");
		}
	}
}
