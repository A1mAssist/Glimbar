using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal interface IWidgetPlacementService
{
	nint GetMonitorHandleAt(double x, double y);
	nint GetPrimaryMonitorHandle();
	bool TryGetPrimaryWorkAreaDip(out WidgetRect area);
	bool TryGetTileRectDip(string tile, out WidgetRect rect);
	(double Width, double Height) GetNominalWidgetSize(WidgetTiles tile, string? clockStyle = null,
		int? sizePercent = null, int dayClockSize = WidgetSizeRules.DefaultTileSize);
}
