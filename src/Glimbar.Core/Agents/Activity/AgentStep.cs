namespace Glimbar.Core.Agents.Activity;

public sealed record AgentStep
{
	public AgentToolKind Kind { get; set; }

	public string Target { get; set; }

	public AgentStep(AgentToolKind kind, string target)
	{
		this.Kind = kind;
		this.Target = target;

	}

	public void Deconstruct(out AgentToolKind kind, out string target)
	{
		kind = Kind;
		target = Target;
	}
}
