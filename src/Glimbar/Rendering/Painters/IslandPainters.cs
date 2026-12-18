using System.Collections.Generic;

namespace Glimbar.Rendering.Painters;

// Composition and lifecycle registry for renderer-owned component painters.
internal sealed class IslandPainters
{
	private readonly List<IslandPainterBase> _lifecycle = new();

	internal ProxyPainter Proxy { get; } = new();
	internal NoteWidgetPainter Note { get; }
	internal TodoWidgetPainter Todo { get; }

	internal IslandPainters(IIslandPaintContext context)
	{
		Note = new NoteWidgetPainter(context);
		Todo = new TodoWidgetPainter(context);
		_lifecycle.Add(Note);
		_lifecycle.Add(Todo);
	}

	internal void ResetCaches(bool releaseSurfaces)
	{
		foreach (IslandPainterBase painter in _lifecycle)
			painter.ResetCaches(releaseSurfaces);
	}

	internal void DisposeResources()
	{
		foreach (IslandPainterBase painter in _lifecycle)
			painter.DisposeResources();
	}
}
