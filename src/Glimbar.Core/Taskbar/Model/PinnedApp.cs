namespace Glimbar.Core.Taskbar.Model;

public sealed record PinnedApp
{
	public string AppKey { get; set; }

	public string LaunchPath { get; set; }

	public string Name { get; set; }

	public PinnedApp(string appKey, string launchPath, string name)
	{
		this.AppKey = appKey;
		this.LaunchPath = launchPath;
		this.Name = name;

	}

	public void Deconstruct(out string appKey, out string launchPath, out string name)
	{
		appKey = AppKey;
		launchPath = LaunchPath;
		name = Name;
	}
}
