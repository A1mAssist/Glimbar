using System;
using System.Collections.Generic;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public static class AgentStateSummary
{
	public static AgentToolKind ClassifyTool(AgentState state, string preview)
	{
		if (state == AgentState.Waiting)
		{
			return AgentToolKind.Asking;
		}
		if (preview.Length == 0 || preview == "Working")
		{
			return AgentToolKind.Thinking;
		}
		if (preview.StartsWith("Editing", StringComparison.Ordinal))
		{
			return AgentToolKind.Editing;
		}
		if (preview.StartsWith("Reading", StringComparison.Ordinal))
		{
			return AgentToolKind.Reading;
		}
		if (preview.StartsWith("Running", StringComparison.Ordinal))
		{
			return AgentToolKind.Command;
		}
		if (preview.StartsWith("Searching", StringComparison.Ordinal))
		{
			return AgentToolKind.Searching;
		}
		if (preview.StartsWith("Looking on the web", StringComparison.Ordinal))
		{
			return AgentToolKind.Web;
		}
		if (preview.StartsWith("Handing work", StringComparison.Ordinal))
		{
			return AgentToolKind.Subagent;
		}
		if (preview.StartsWith("Planning", StringComparison.Ordinal))
		{
			return AgentToolKind.Planning;
		}
		return AgentToolKind.Other;
	}

	public static (int Working, int Waiting, int Done, int Errors) CountStates(IEnumerable<AgentSession> sessions)
	{
		int working = 0;
		int waiting = 0;
		int done = 0;
		int errors = 0;
		foreach (AgentSession session in sessions)
		{
			switch (session.State)
			{
				case AgentState.Working:
				case AgentState.Unknown:
					working++;
					break;
				case AgentState.Waiting:
					waiting++;
					break;
				case AgentState.Done:
					done++;
					break;
				case AgentState.Error:
					errors++;
					break;
			}
		}
		return (Working: working, Waiting: waiting, Done: done, Errors: errors);
	}
}
