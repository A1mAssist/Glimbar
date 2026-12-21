namespace Glimbar.App;

public sealed record AppRule
{
	public string Process { get; set; }

	public string ExecutablePath { get; set; } = "";

	public string Publisher { get; set; } = "";

	public string WindowClass { get; set; } = "";

	public string MonitorId { get; set; } = "";

	public AppBehaviour Behaviour { get; set; }

	public AppRule(string process, AppBehaviour behaviour)
	{
		this.Process = process;
		this.Behaviour = behaviour;
	}

	public void Deconstruct(out string process, out AppBehaviour behaviour)
	{
		process = Process;
		behaviour = Behaviour;
	}
}
