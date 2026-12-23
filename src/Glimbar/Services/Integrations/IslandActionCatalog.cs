using System.Collections.Generic;
using Glimbar.Core.Security;

namespace Glimbar.Services.Integrations;

/// <summary>
/// The actions that can be assigned to a global Glimbar hotkey.
/// </summary>
public static class IslandActionCatalog
{
	public const string ToggleCard = "toggle-card";
	public const string Launchpad = "launchpad";
	public const string TaskView = "task-view";
	public const string PlayPause = "play-pause";
	public const string Timer = "timer";
	public const string Hide = "hide";
	public const string MicMute = "mic-mute";
	public const string Output = "output";
	public const string PowerMode = "power-mode";
	public const string ColorPick = "color-pick";
	public const string Screenshot = "screenshot";
	public const string ScreenRecord = "screen-record";
	public const string NewReminder = "new-reminder";
	public const string LaunchSlot1 = "launch-slot-1";
	public const string LaunchSlot2 = "launch-slot-2";
	public const string LaunchSlot3 = "launch-slot-3";
	public const string LaunchSlot4 = "launch-slot-4";
	public const string LaunchSlot5 = "launch-slot-5";
	public const string LaunchSlot6 = "launch-slot-6";

	// Win+Tab belongs to the separate opt-in switch, never the global task-view binding.
	internal static bool IsReservedTaskViewShortcut(string action, string gesture) =>
		action == TaskView && HotkeyGesture.TryParse(gesture, out var parsed)
		&& parsed is { Modifiers: HotkeyGesture.WinModifier, VirtualKey: 0x09 };

	public static readonly IReadOnlyList<(string Key, string Label)> HotkeyActions =
	[
		(ToggleCard, "Open or close the island"),
		(Launchpad, "Open or close Launchpad"),
		(TaskView, "Open Glimbar task view"),
		(PlayPause, "Play / pause"),
		(Timer, "Start, pause or resume the timer"),
		(Hide, "Hide or show Glimbar"),
		(MicMute, "Mute or unmute the microphone"),
		(Output, "Switch to the next audio output"),
		(PowerMode, "Cycle the Windows power mode"),
		(ColorPick, "Copy the colour under the cursor"),
		(Screenshot, "Screenshot of every monitor, to Pictures and the shelf"),
		(ScreenRecord, "Start or stop recording the screen"),
		(NewReminder, "New reminder"),
		(LaunchSlot1, "Open launcher slot 1"),
		(LaunchSlot2, "Open launcher slot 2"),
		(LaunchSlot3, "Open launcher slot 3"),
		(LaunchSlot4, "Open launcher slot 4"),
		(LaunchSlot5, "Open launcher slot 5"),
		(LaunchSlot6, "Open launcher slot 6")
	];
}
