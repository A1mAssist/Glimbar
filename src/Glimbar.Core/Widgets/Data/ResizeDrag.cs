namespace Glimbar.Core.Widgets.Data;

public record struct ResizeDrag(double Width, double Height, double Dx, double Dy, bool First, bool Snap = true);
