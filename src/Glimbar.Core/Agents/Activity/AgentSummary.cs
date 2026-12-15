using System.Collections.Generic;

namespace Glimbar.Core.Agents.Activity;

public sealed record AgentSummary
{
	public string Title { get; set; }

	public string Prompt { get; set; }

	public string Reply { get; set; }

	public AgentActivityMetrics Activity { get; set; }

	public string FirstPrompt { get; set; }

	public IReadOnlyList<AgentStep>? Steps { get; set; }

	public int TodoDone { get; set; }

	public int TodoTotal { get; set; }

	public static readonly AgentSummary Empty = new AgentSummary("", "", "", AgentActivityMetrics.Empty, "");

	public AgentSummary(string title, string prompt, string reply, AgentActivityMetrics activity, string firstPrompt = "", IReadOnlyList<AgentStep>? steps = null, int todoDone = 0, int todoTotal = 0)
	{
		this.Title = title;
		this.Prompt = prompt;
		this.Reply = reply;
		this.Activity = activity;
		this.FirstPrompt = firstPrompt;
		this.Steps = steps;
		this.TodoDone = todoDone;
		this.TodoTotal = todoTotal;

	}

	public string Name
	{
		get
		{
			if (Title.Length <= 0)
			{
				return FirstPrompt;
			}
			return Title;
		}
	}

	public void Deconstruct(
		out string title,
		out string prompt,
		out string reply,
		out AgentActivityMetrics activity,
		out string firstPrompt,
		out IReadOnlyList<AgentStep>? steps,
		out int todoDone,
		out int todoTotal)
	{
		title = Title;
		prompt = Prompt;
		reply = Reply;
		activity = Activity;
		firstPrompt = FirstPrompt;
		steps = Steps;
		todoDone = TodoDone;
		todoTotal = TodoTotal;
	}
}
