using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class PinChangesCalculator
{
	public static PinChanges CalculateChanges(IReadOnlyCollection<string>? seen, IReadOnlyList<string> storedPaths, IReadOnlyCollection<string> configuredPaths)
	{
		if (storedPaths.Count == 0)
		{
			return new PinChanges(Array.Empty<string>(), Array.Empty<string>(), Array.AsReadOnly<string>((seen ?? Array.Empty<string>()).ToArray()));
		}
		HashSet<string> previouslySeen = new HashSet<string>(seen ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		HashSet<string> stored = new HashSet<string>(storedPaths, StringComparer.OrdinalIgnoreCase);
		HashSet<string> configured = new HashSet<string>(configuredPaths, StringComparer.OrdinalIgnoreCase);
		string[] added = storedPaths.Where((string item) => !previouslySeen.Contains(item) && !configured.Contains(item)).ToArray();
		string[] removed = previouslySeen.Where((string item) => !stored.Contains(item) && configured.Contains(item)).ToArray();
		return new PinChanges(added, removed, Array.AsReadOnly<string>(storedPaths.ToArray()));
	}
}
