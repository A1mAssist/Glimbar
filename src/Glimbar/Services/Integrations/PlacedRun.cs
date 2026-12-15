using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal record struct PlacedRun(ShapedTextRun Run, float X, int Line, SKColor Color);
