using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public sealed record AgentSignal
{
	public AgentKind Agent { get; set; }

	public string SessionId { get; set; }

	public string Folder { get; set; }

	public AgentSignalKind Kind { get; set; }

	public string Detail { get; set; }

	public int? Pid { get; set; }

	public string Transcript { get; set; }

	public string Label { get; set; }

	public AgentSignal(AgentKind agent, string sessionId, string folder, AgentSignalKind kind, string detail = "", int? pid = null, string transcript = "", string label = "")
	{
		this.Agent = agent;
		this.SessionId = sessionId;
		this.Folder = folder;
		this.Kind = kind;
		this.Detail = detail;
		this.Pid = pid;
		this.Transcript = transcript;
		this.Label = label;

	}

	public void Deconstruct(out AgentKind agent, out string sessionId, out string folder, out AgentSignalKind kind, out string detail, out int? pid, out string transcript, out string label)
	{
		agent = Agent;
		sessionId = SessionId;
		folder = Folder;
		kind = Kind;
		detail = Detail;
		pid = Pid;
		transcript = Transcript;
		label = Label;
	}
}
