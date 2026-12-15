using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public sealed record ShelfSelection
{
	private static readonly ImmutableHashSet<string> EmptyPaths = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

	public static ShelfSelection Empty { get; } = new(false, EmptyPaths);

	public bool Active { get; set; }

	public ImmutableHashSet<string> Paths { get; set; }

	public ShelfSelection(bool active, ImmutableHashSet<string> paths)
	{
		Active = active;
		Paths = paths;
	}

	public ShelfSelection Activate() => Active ? this : this with { Active = true };

	public ShelfSelection Clear() => Empty;

	public bool Contains(string path) => Paths.Contains(path);

	public ShelfSelection Toggle(string path) => new(true, Paths.Contains(path) ? Paths.Remove(path) : Paths.Add(path));

	public ShelfSelection WithPaths(IEnumerable<string> paths) => new(true, EmptyPaths.Union(paths));

	public ShelfSelection ClearPaths() => this with { Paths = EmptyPaths };

	public bool ContainsAll(IReadOnlyList<string> paths) => paths.Count > 0 && paths.All(Paths.Contains);

	public ShelfSelection Retain(IReadOnlyList<string> paths)
	{
		if (paths.Count == 0)
		{
			return !Active && Paths.IsEmpty ? this : Empty;
		}
		ImmutableHashSet<string> retained = Paths.Intersect(paths);
		return retained.Count == Paths.Count ? this : this with { Paths = retained };
	}

	public IReadOnlyList<string> VisiblePaths(IReadOnlyList<string> paths, string currentPath)
	{
		if (!Active)
		{
			return [currentPath];
		}
		var visible = Paths.Add(currentPath);
		return paths.Where(visible.Contains).ToList().AsReadOnly();
	}

	public void Deconstruct(out bool active, out ImmutableHashSet<string> paths)
	{
		active = Active;
		paths = Paths;
	}
}
