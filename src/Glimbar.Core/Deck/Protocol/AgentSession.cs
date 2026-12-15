using System;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public sealed record AgentSession
{
	public AgentKind Agent
	{
		get;
		set
		{
			field = value;
			if (SessionId != null) Key = $"{value}:{SessionId}";
		}
	}

	public string SessionId
	{
		get;
		set
		{
			field = value;
			Key = $"{Agent}:{value}";
		}
	}

	public string Folder
	{
		get;
		set
		{
			field = value;
			var path = value.AsSpan().TrimEnd("\\/");
			int start = path.LastIndexOfAny('\\', '/') + 1;
			Project = start == 0 && path.Length == value.Length ? value : path[start..].ToString();
		}
	}

	public AgentState State { get; set; }

	public string Detail { get; set; }

	public DateTimeOffset Since { get; set; }

	public DateTimeOffset LastEvent { get; set; }

	public int? Pid { get; set; }

	public string Transcript { get; set; }

	public string Label { get; set; }

	public AgentSession(AgentKind agent, string sessionId, string folder, AgentState state, string detail, DateTimeOffset since, DateTimeOffset lastEvent, int? pid, string transcript = "", string label = "")
	{
		this.Agent = agent;
		this.SessionId = sessionId;
		this.Folder = folder;
		this.State = state;
		this.Detail = detail;
		this.Since = since;
		this.LastEvent = lastEvent;
		this.Pid = pid;
		this.Transcript = transcript;
		this.Label = label;

	}

	public string Key { get; private set; } = "";
	public string Project { get; private set; } = "";

	public int Urgency => State switch
	{
		AgentState.Waiting => 0,
		AgentState.Error => 1,
		AgentState.Working => 2,
		AgentState.Done => 3,
		AgentState.Unknown => 4,
		_ => 5,
	};

	public void Deconstruct(out AgentKind agent, out string sessionId, out string folder, out AgentState state, out string detail, out DateTimeOffset since, out DateTimeOffset lastEvent, out int? pid, out string transcript, out string label)
	{
		agent = Agent;
		sessionId = SessionId;
		folder = Folder;
		state = State;
		detail = Detail;
		since = Since;
		lastEvent = LastEvent;
		pid = Pid;
		transcript = Transcript;
		label = Label;
	}
}
