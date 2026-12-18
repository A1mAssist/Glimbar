using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal readonly record struct WallpaperLayer(BgraFrame Frame, NativeRect Bounds);
