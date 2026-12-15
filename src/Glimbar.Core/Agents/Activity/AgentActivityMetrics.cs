using System;
using System.Collections.Generic;

namespace Glimbar.Core.Agents.Activity;

public sealed record AgentActivityMetrics
{
	public IReadOnlyList<string> EditedFiles { get; set; }

	public int Commands { get; set; }

	public int Reads { get; set; }

	public int Searches { get; set; }

	public int WebLookups { get; set; }

	public int Other { get; set; }

	public static readonly AgentActivityMetrics Empty = new AgentActivityMetrics(Array.Empty<string>(), 0, 0, 0, 0, 0);

	public AgentActivityMetrics(IReadOnlyList<string> editedFiles, int commands, int reads, int searches, int webLookups, int other)
	{
		this.EditedFiles = editedFiles;
		this.Commands = commands;
		this.Reads = reads;
		this.Searches = searches;
		this.WebLookups = webLookups;
		this.Other = other;

	}

	public bool IsEmpty
	{
		get
		{
			if (EditedFiles.Count == 0 && Commands == 0 && Reads == 0 && Searches == 0 && WebLookups == 0)
			{
				return Other == 0;
			}
			return false;
		}
	}

	public void Deconstruct(
		out IReadOnlyList<string> editedFiles,
		out int commands,
		out int reads,
		out int searches,
		out int webLookups,
		out int other)
	{
		editedFiles = EditedFiles;
		commands = Commands;
		reads = Reads;
		searches = Searches;
		webLookups = WebLookups;
		other = Other;
	}
}
