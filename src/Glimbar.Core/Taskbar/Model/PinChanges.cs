using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public sealed record PinChanges
{
	public IReadOnlyList<string> Added { get; set; }

	public IReadOnlyList<string> Removed { get; set; }

	public IReadOnlyList<string> Seen { get; set; }

	public PinChanges(IReadOnlyList<string> added, IReadOnlyList<string> removed, IReadOnlyList<string> seen)
	{
		this.Added = added;
		this.Removed = removed;
		this.Seen = seen;

	}

	public bool Any
	{
		get
		{
			if (Added.Count <= 0)
			{
				return Removed.Count > 0;
			}
			return true;
		}
	}

	public void Deconstruct(
		out IReadOnlyList<string> added,
		out IReadOnlyList<string> removed,
		out IReadOnlyList<string> seen)
	{
		added = Added;
		removed = Removed;
		seen = Seen;
	}
}
