using System;
using System.Collections.Generic;
using Glimbar.Configuration;

namespace Glimbar.Windowing;

internal sealed record StartActions
{
	public Action<string> Launch { get; set; }

	public Action<string> LaunchAsAdmin { get; set; }

	public Action<string, string> PinToTaskbar { get; set; }

	public Action<IReadOnlyList<string>> SavePins { get; set; }

	public Action<StartPower> Power { get; set; }

	public Action<string, string> OpenFileLocation { get; set; }

	public Action<string> Uninstall { get; set; }

	public Action<IReadOnlyList<string>> SaveRecent { get; set; }

	public StartActions(Action<string> launch, Action<string> launchAsAdmin, Action<string, string> pinToTaskbar, Action<IReadOnlyList<string>> savePins, Action<StartPower> power, Action<string, string> openFileLocation, Action<string> uninstall)
	{
		this.Launch = launch;
		this.LaunchAsAdmin = launchAsAdmin;
		this.PinToTaskbar = pinToTaskbar;
		this.SavePins = savePins;
		this.Power = power;
		this.OpenFileLocation = openFileLocation;
		this.Uninstall = uninstall;
		this.SaveRecent = delegate
		{
		};
	}

	public void Deconstruct(
		out Action<string> launch,
		out Action<string> launchAsAdmin,
		out Action<string, string> pinToTaskbar,
		out Action<IReadOnlyList<string>> savePins,
		out Action<StartPower> power,
		out Action<string, string> openFileLocation,
		out Action<string> uninstall)
	{
		launch = Launch;
		launchAsAdmin = LaunchAsAdmin;
		pinToTaskbar = PinToTaskbar;
		savePins = SavePins;
		power = Power;
		openFileLocation = OpenFileLocation;
		uninstall = Uninstall;
	}
}
