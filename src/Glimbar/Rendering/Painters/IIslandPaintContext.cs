using Glimbar.Platform.Graphics;

namespace Glimbar.Rendering.Painters;

// Shared drawing infrastructure only. Component state and snapshots stay with each painter.
internal interface IIslandPaintContext : IProxyPaintContext
{
	ThemePalette Theme { get; }
}
