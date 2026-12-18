using System;
using System.Collections.Generic;

namespace Glimbar.Core.Agents.Activity;

public sealed class AgentActivityAggregator
{
	private readonly AgentTranscriptReader.AgentTranscriptReaderState _state = new AgentTranscriptReader.AgentTranscriptReaderState();

	public void Ingest(IEnumerable<string> transcriptLines)
	{
		foreach (string item in transcriptLines)
		{
			AgentTranscriptReader.TryReadLine(item, _state);
		}
	}

	internal void IngestUtf8(IEnumerable<ReadOnlyMemory<byte>> transcriptLines)
	{
		foreach (ReadOnlyMemory<byte> item in transcriptLines)
		{
			AgentTranscriptReader.TryReadLine(item, _state);
		}
	}

	public AgentSummary AgentSummary => _state.ToSummary();
}
