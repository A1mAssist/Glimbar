using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Glimbar.Core.Clipboard;

public static class CaptureRecorderState
{
	public enum LogEvent
	{
		None,
		RecordStarted,
		RecordStopped,
		ReplayStarted,
		ReplayStopped,
		ClipClosed,
		Sessions
	}

	public record struct CaptureLogState(bool Recording, bool Replay)
	{
		public CaptureLogState ApplyLogLine(string line)
		{
			return ParseLogEvent(line, out bool recording, out bool replay) switch
			{
				LogEvent.RecordStarted => this with { Recording = true },
				LogEvent.RecordStopped or LogEvent.ClipClosed => this with { Recording = false },
				LogEvent.ReplayStarted => this with { Replay = true },
				LogEvent.ReplayStopped => this with { Replay = false },
				LogEvent.Sessions => new(recording, replay),
				_ => this
			};
		}
	}

	public record struct CaptureShortcut(IReadOnlyList<int> Keys)
	{
		public const int ShiftKeyCode = 16;
		public const int ControlKeyCode = 17;
		public const int AltKeyCode = 18;
		private const int LeftWindowsKey = 91;
		private const int RightWindowsKey = 92;

		public int Key => Keys.LastOrDefault(code => code is not
			(ShiftKeyCode or ControlKeyCode or AltKeyCode or LeftWindowsKey or RightWindowsKey));

		public bool MatchesShortcut(int virtualKey, bool shiftDown, bool controlDown, bool altDown)
		{
			return virtualKey != 0 && virtualKey == Key
				&& shiftDown == Keys.Contains(ShiftKeyCode)
				&& controlDown == Keys.Contains(ControlKeyCode)
				&& altDown == Keys.Contains(AltKeyCode);
		}
	}

	public sealed record ShareSettings
	{
		public bool ReplayWanted { get; set; }

		public IReadOnlyList<CaptureShortcut> Shortcuts { get; set; }

		public static readonly ShareSettings Default = new(false,
		[
			new CaptureShortcut([CaptureShortcut.AltKeyCode, 120]), // Alt+F9
			new CaptureShortcut([CaptureShortcut.AltKeyCode, CaptureShortcut.ShiftKeyCode, 121]), // Alt+Shift+F10
			new CaptureShortcut([CaptureShortcut.AltKeyCode, 90]) // Alt+Z
		]);

		public ShareSettings(bool replayWanted, IReadOnlyList<CaptureShortcut> shortcuts)
		{
			ReplayWanted = replayWanted;
			Shortcuts = shortcuts;
		}

		public void Deconstruct(out bool replayWanted, out IReadOnlyList<CaptureShortcut> shortcuts)
		{
			replayWanted = ReplayWanted;
			shortcuts = Shortcuts;
		}
	}

	public record struct CaptureSnapshot(bool OverlayOn, ShareSettings Share, CaptureLogState Log,
		bool ReplayRunning, bool PanelOpen, double SecondsSinceShortcut);

	public const double OverlayHintSeconds = 5.0;

	public const double ShortcutHintSeconds = 6.0;

	private static readonly string[] _shortcutSettingNames = new string[3]
	{
		"RecordToggle",
		"DVRToggle",
		"OpenIGO"
	};

	private const int TransparentWindowStyle = 32;

	public static LogEvent ParseLogEvent(string line, out bool recording, out bool replay)
	{
		recording = false;
		replay = false;
		if (string.IsNullOrEmpty(line))
		{
			return LogEvent.None;
		}
		if (line.Contains("CaptureControlRecord: cmd(", StringComparison.Ordinal))
		{
			if (line.Contains("cmd(1)", StringComparison.Ordinal))
			{
				return LogEvent.RecordStarted;
			}
			if (line.Contains("cmd(2)", StringComparison.Ordinal))
			{
				return LogEvent.RecordStopped;
			}
			if (line.Contains("cmd(3)", StringComparison.Ordinal))
			{
				return LogEvent.ReplayStarted;
			}
			if (line.Contains("cmd(4)", StringComparison.Ordinal))
			{
				return LogEvent.ReplayStopped;
			}
			return LogEvent.None;
		}
		int sessionsMarker = line.IndexOf("active concurrent sessions [", StringComparison.Ordinal);
		if (sessionsMarker >= 0)
		{
			int start = sessionsMarker + "active concurrent sessions [".Length;
			int end = line.IndexOf(']', start);
			string sessions = end <= start ? "" : line.Substring(start, end - start);
			recording = sessions.Contains("MR", StringComparison.Ordinal);
			replay = sessions.Contains("IR", StringComparison.Ordinal);
			return LogEvent.Sessions;
		}
		if (line.Contains("EvaluateDVRStop: IR(0)", StringComparison.Ordinal))
		{
			return LogEvent.ReplayStopped;
		}
		if (line.Contains("MFMuxer::OnMuxerStop", StringComparison.Ordinal))
		{
			return LogEvent.ClipClosed;
		}
		return LogEvent.None;
	}

	public static ShareSettings ParseShareSettings(string? json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return ShareSettings.Default;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object ||
				!jsonDocument.RootElement.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
			{
				return ShareSettings.Default;
			}
			bool replayWanted = settings.TryGetProperty("video", out var video) && video.ValueKind == JsonValueKind.Object
				&& video.TryGetProperty("irEnabled", out var irEnabled) && irEnabled.ValueKind == JsonValueKind.True;
			var shortcuts = new List<CaptureShortcut>();
			if (settings.TryGetProperty("shortcuts", out var shortcutSettings) && shortcutSettings.ValueKind == JsonValueKind.Object)
			{
				foreach (string propertyName in _shortcutSettingNames)
				{
					if (shortcutSettings.TryGetProperty(propertyName, out var keyCodes) && keyCodes.ValueKind == JsonValueKind.Array)
					{
						int[] keys = (from key in keyCodes.EnumerateArray()
									  where key.ValueKind == JsonValueKind.Number && key.TryGetInt32(out var _)
									  select key.GetInt32()).ToArray();
						var shortcut = new CaptureShortcut(keys);
						if (shortcut.Key != 0)
						{
							shortcuts.Add(shortcut);
						}
					}
				}
			}
			return new ShareSettings(replayWanted, shortcuts.Count == 0 ? ShareSettings.Default.Shortcuts : shortcuts);
		}
		catch (JsonException)
		{
			return ShareSettings.Default;
		}
	}

	public static bool IsOverlayPanelOpen(bool isVisible, int extendedStyle)
	{
		return isVisible && (extendedStyle & TransparentWindowStyle) == 0;
	}

	public static double GetSecondsSinceShortcut(long nowMilliseconds, long? lastShortcutMilliseconds)
	{
		if (lastShortcutMilliseconds is long lastShortcut)
		{
			return (double)(nowMilliseconds - lastShortcut) / 1000.0;
		}
		return double.PositiveInfinity;
	}

	public static bool HasCaptureActivity(CaptureSnapshot state) => state.OverlayOn &&
		(state.SecondsSinceShortcut < ShortcutHintSeconds || state.Log.Recording || state.Log.Replay
			|| state.ReplayRunning || state.Share.ReplayWanted || state.PanelOpen);

	public static string DescribeCaptureActivity(CaptureSnapshot state)
	{
		if (!HasCaptureActivity(state))
		{
			return "";
		}
		List<string> reasons = new List<string>();
		if (state.ReplayRunning)
		{
			reasons.Add("its registry says Instant Replay runs");
		}
		if (state.Share.ReplayWanted)
		{
			reasons.Add("its settings file has Instant Replay on");
		}
		if (state.Log.Replay)
		{
			reasons.Add("its capture log says Instant Replay runs");
		}
		if (state.Log.Recording)
		{
			reasons.Add("its capture log says a recording runs");
		}
		if (state.PanelOpen)
		{
			reasons.Add("its overlay panel is open");
		}
		if (state.SecondsSinceShortcut < ShortcutHintSeconds)
		{
			reasons.Add("a capture shortcut was just pressed");
		}
		return string.Join(", ", reasons);
	}

	public static bool IsReplayActiveOrEnabled(CaptureSnapshot state) =>
		state.OverlayOn && (state.ReplayRunning || state.Log.Replay || state.Share.ReplayWanted);

	public static string DescribeCaptureDataSources(bool hasReplayRegistryValue, bool hasSettingsFile, bool hasCaptureLog)
	{
		if (hasReplayRegistryValue & hasSettingsFile & hasCaptureLog)
		{
			return "Card recorder: NVIDIA's overlay is on; its registry value, settings file and capture log are where expected";
		}
		if (!hasReplayRegistryValue & hasSettingsFile & hasCaptureLog)
		{
			return "Card recorder: NVIDIA's overlay is on; its registry has no value for Instant Replay (it may not have run here yet), so its settings file and capture log say whether it runs";
		}
		List<string> missingSources = new List<string>();
		if (!hasReplayRegistryValue)
		{
			missingSources.Add("the registry value for Instant Replay running");
		}
		if (!hasSettingsFile)
		{
			missingSources.Add("the overlay's settings file");
		}
		if (!hasCaptureLog)
		{
			missingSources.Add("the capture log");
		}
		return "Card recorder: NVIDIA's overlay is on but " + string.Join(", ", missingSources) + " is not where expected: Instant Replay may go unnoticed (a changed NVIDIA app?)";
	}

	public static bool ShouldReportMissingReplayRegistryValue(CaptureSnapshot state, bool hasReplayRegistryValue) =>
		state.OverlayOn && !hasReplayRegistryValue && (state.Log.Replay || state.Share.ReplayWanted);

	public static string ResolveCaptureSurface(string themeName, bool isPaletteTheme, bool isCaptureExclusionActive)
	{
		if (!(isPaletteTheme & isCaptureExclusionActive))
		{
			return themeName;
		}
		return "black";
	}
}
