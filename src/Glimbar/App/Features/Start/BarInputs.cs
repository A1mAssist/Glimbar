using System.Collections.Generic;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using BarPins = Glimbar.App.BarPins;

// The taskbar partials still name BarInputs without a feature namespace import.
namespace Glimbar.App;

internal sealed record BarInputs
{
	public string WindowScreens { get; set; }
	public ShellState Shell { get; set; }
	public BarPins Pins { get; set; }
	public long Minute { get; set; }
	public bool Music { get; set; }
	public bool Playing { get; set; }
	public int Artwork { get; set; }
	public string? Timer { get; set; }
	public bool TimerPaused { get; set; }
	public VolumeSnapshot Volume { get; set; }
	internal IReadOnlyList<AppVolume> AppVolumes { get; init; } = [];
	public PowerSnapshot Power { get; set; }
	public NetworkSnapshot Network { get; set; }
	internal bool? BluetoothOn { get; init; }
	public bool AllTray { get; set; }
	public long InputKeyboard { get; init; }
	public bool? ChineseInputMode { get; init; }
	public bool IsMicrosoftPinyin { get; init; }
	public bool ShowInputRegion { get; init; }
	internal (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) Keyboard =>
		(InputKeyboard, ChineseInputMode, IsMicrosoftPinyin, ShowInputRegion);
	public bool ShowMediaControls { get; set; }
	public bool ShowClockSeconds { get; set; }
	public bool ShowLaunchpad { get; init; }
	public bool Quiet { get; set; }
	public IReadOnlyList<string> AppOrder { get; init; } = [];
	public IReadOnlyList<string> TrayOrder { get; init; } = [];
	public IReadOnlyDictionary<string, bool> TrayVisibility { get; init; } = new Dictionary<string, bool>();

	public BarInputs(string windowScreens, ShellState shell, BarPins pins, long minute, bool music, bool playing,
		int artwork, string? timer, VolumeSnapshot volume, PowerSnapshot power, NetworkSnapshot network,
		bool allTray, long inputKeyboard = 0L, bool quiet = false,
		bool? chineseInputMode = null, bool showMediaControls = true, bool showClockSeconds = false,
		bool isMicrosoftPinyin = false, bool showInputRegion = true, bool timerPaused = false)
	{
		WindowScreens = windowScreens;
		Shell = shell;
		Pins = pins;
		Minute = minute;
		Music = music;
		Playing = playing;
		Artwork = artwork;
		Timer = timer;
		TimerPaused = timerPaused;
		Volume = volume;
		Power = power;
		Network = network;
		AllTray = allTray;
		InputKeyboard = inputKeyboard;
		ChineseInputMode = chineseInputMode;
		IsMicrosoftPinyin = isMicrosoftPinyin;
		ShowInputRegion = showInputRegion;
		ShowMediaControls = showMediaControls;
		ShowClockSeconds = showClockSeconds;
		Quiet = quiet;
	}

	public void Deconstruct(
		out string windowScreens,
		out ShellState shell,
		out BarPins pins,
		out long minute,
		out bool music,
		out bool playing,
		out int artwork,
		out string? timer,
		out VolumeSnapshot volume,
		out PowerSnapshot power,
		out NetworkSnapshot network,
		out bool allTray,
		out long inputKeyboard,
		out bool quiet)
	{
		windowScreens = WindowScreens;
		shell = Shell;
		pins = Pins;
		minute = Minute;
		music = Music;
		playing = Playing;
		artwork = Artwork;
		timer = Timer;
		volume = Volume;
		power = Power;
		network = Network;
		allTray = AllTray;
		inputKeyboard = InputKeyboard;
		quiet = Quiet;
	}
}
