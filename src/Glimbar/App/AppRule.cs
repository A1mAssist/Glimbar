namespace Glimbar.App;

public sealed record AppRule
{
	public string Process { get; set; }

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
