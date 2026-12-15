using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Rendering;

public record struct AgentsPanelState(
	AgentSessionCollection Board,
	DateTimeOffset Now,
	bool Connected,
	AgentSession? Open = null,
	AgentSummary? Summary = null,
	bool? CanType = null,
	IReadOnlyDictionary<string, string>? Names = null,
	string HostApp = "",
	IReadOnlyCollection<string>? Unseen = null,
	int Scroll = 0)
{
	public static readonly AgentsPanelState Empty = new(AgentSessionCollection.Empty, DateTimeOffset.MinValue, false);
	public AgentSession? Lead => Board.Lead;
	public IReadOnlyList<AgentSession> Ordered => Board.OrderByUnseen(Unseen);
	public IReadOnlyList<AgentSession> Sessions => Board.Sessions;
	public IReadOnlyList<AgentSession> ByUrgency => Board.Ranked;
	public bool IsUnseen(AgentSession session) => Unseen?.Contains(session.Key) == true;
	public string GetTitle(AgentSession session) =>
		session.Transcript.Length == 0 ? "" : Names?.GetValueOrDefault(session.Transcript) ?? "";
}
