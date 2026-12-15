namespace Glimbar.Shell.Taskbar;

public sealed record RunningApp
{
	public string LaunchPath { get; set; }

	public string Name { get; set; }

	public string Program { get; set; }

	public RunningApp(string launchPath, string name, string program = "")
	{
		this.LaunchPath = launchPath;
		this.Name = name;
		this.Program = program;
	}

	public void Deconstruct(out string launchPath, out string name, out string program)
	{
		launchPath = LaunchPath;
		name = Name;
		program = Program;
	}
}
