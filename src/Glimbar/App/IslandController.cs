using System;
using Glimbar.App.Runtime;

namespace Glimbar.App;

internal sealed class IslandController : IDisposable
{
	private readonly IslandRuntimeComposition _runtime = IslandRuntimeComposition.Create();

	public bool OpenSettingsOnStartup
	{
		get => _runtime.OpenSettingsOnStartup;
		set => _runtime.OpenSettingsOnStartup = value;
	}

	internal void OpenSettingsFromExternalLaunch(bool openSettings, Action acknowledged) => _runtime.OpenSettingsFromExternalLaunch(openSettings, acknowledged);

	internal void ConfigureDemo(string? demoMode) => _runtime.ConfigureDemo(demoMode);

	public int Run() => _runtime.Run();

	public void Dispose() => _runtime.Dispose();

	public void RestoreTaskbarAndRemoveTrayIcon() => _runtime.RestoreTaskbarAndRemoveTrayIcon();
}
