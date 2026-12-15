using System;
using System.Collections.Generic;

namespace Glimbar.Platform.Windows;

internal sealed class MicrophoneSessionUsers
{
	private static readonly HashSet<string> BackgroundAudioProcesses = new(StringComparer.OrdinalIgnoreCase)
	{
		"obs64", "obs32", "audacity", "streamlabs obs", "xsplit.core", "vmix64", "medal", "sharex",
		"nvidia broadcast", "nvidia rtx voice", "voicemeeter", "voicemeeter_x64", "voicemeeterpro",
		"voicemeeterpro_x64", "voicemeeter8", "voicemeeter8x64", "wavelink", "elgato wave link",
		"sonarstudio", "steelseriessonar", "krisp", "gamebar", "gamebarftserver"
	};

	private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
	private readonly List<string> _ids = [];
	private readonly List<string> _processNames = [];

	public IReadOnlyList<string> Ids => _ids;

	public static bool IsBackgroundAudioProcess(string processName) => BackgroundAudioProcesses.Contains(processName);

	public void Add(string appId, string processName)
	{
		// Keep the first raw identity and its process name, even for an unresolved process.
		if (!_seen.Add(SensorActivityReader.NormalizeProcessName(appId)))
			return;

		_ids.Add(appId);
		_processNames.Add(processName);
	}

	public (bool InUse, bool ByApp, string App) GetActivity(IReadOnlyCollection<string> ignoredApps)
	{
		// A system service can use the microphone without starting an app call.
		bool inUse = SensorActivityReader.FindFirstAllowedIndex(_ids, ignoredApps) >= 0;
		int appIndex = SensorActivityReader.FindFirstUserIndex(_ids, ignoredApps);
		return (inUse, appIndex >= 0, appIndex >= 0 ? GetCallAppName(_processNames[appIndex]) : "");
	}

	private static string GetCallAppName(string processName) => processName.ToLowerInvariant() switch
	{
		"" => "",
		"discord" or "discordptb" or "discordcanary" => "Discord",
		"ms-teams" or "teams" => "Teams",
		"zoom" or "cpthost" => "Zoom",
		"whatsapp" or "whatsapp.root" => "WhatsApp",
		"telegram" => "Telegram",
		"skype" => "Skype",
		"slack" => "Slack",
		"signal" => "Signal",
		"chrome" or "msedge" or "firefox" or "vivaldi" or "brave" or "opera" => "your browser",
		_ => char.ToUpperInvariant(processName[0]) + processName[1..]
	};
}
