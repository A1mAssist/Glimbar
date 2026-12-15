namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed record RunningApp
	{
		public string Process { get; set; }

		public string Name { get; set; }

		public string? Path { get; set; }

		public RunningApp(string process, string name, string? path)
		{
			this.Process = process;
			this.Name = name;
			this.Path = path;
		}

		public void Deconstruct(out string process, out string name, out string? path)
		{
			process = Process;
			name = Name;
			path = Path;
		}
	}
}
