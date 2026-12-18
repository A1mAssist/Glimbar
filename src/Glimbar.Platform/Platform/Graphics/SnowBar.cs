using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal record struct SnowBar(NativeRect Screen, IslandSide Edge, NativeRect? Body);
