namespace Glimbar.Platform.Interop;

public sealed record InstalledApp
{
	public string Name { get; set; }

	public string ShellPath { get; set; }

	public InstalledApp(string name, string shellPath)
	{
		this.Name = name;
		this.ShellPath = shellPath;
	}

	public void Deconstruct(out string name, out string shellPath)
	{
		name = Name;
		shellPath = ShellPath;
	}
}
