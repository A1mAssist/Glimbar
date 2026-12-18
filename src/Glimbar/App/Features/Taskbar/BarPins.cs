using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.App;

// Stays in Glimbar.App so the controller partials outside this domain keep resolving the name.
internal sealed record BarPins
{
	public IReadOnlyList<TaskbarPin> From { get; set; }
	public IReadOnlyList<PinnedApp> Pins { get; set; }
	public IReadOnlyDictionary<string, string> Aliases { get; set; }

	public BarPins(IReadOnlyList<TaskbarPin> from, IReadOnlyList<PinnedApp> pins,
		IReadOnlyDictionary<string, string> aliases)
	{
		From = from;
		Pins = pins;
		Aliases = aliases;
	}

	public void Deconstruct(out IReadOnlyList<TaskbarPin> from, out IReadOnlyList<PinnedApp> pins,
		out IReadOnlyDictionary<string, string> aliases)
	{
		from = From;
		pins = Pins;
		aliases = Aliases;
	}
}
