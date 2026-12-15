using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public sealed record MicMutePlan
{
	public MicMuteMemory Memory { get; set; }

	public IReadOnlyList<string> Mute { get; set; }

	public IReadOnlyList<string> Unmute { get; set; }

	public MicMutePlan(MicMuteMemory memory, IReadOnlyList<string> mute, IReadOnlyList<string> unmute)
	{
		this.Memory = memory;
		this.Mute = mute;
		this.Unmute = unmute;

	}

	public void Deconstruct(
		out MicMuteMemory memory,
		out IReadOnlyList<string> mute,
		out IReadOnlyList<string> unmute)
	{
		memory = Memory;
		mute = Mute;
		unmute = Unmute;
	}
}
