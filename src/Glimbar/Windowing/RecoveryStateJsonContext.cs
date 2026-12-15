using System.Text.Json.Serialization;
using Glimbar.Core.Common;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Windowing;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WallpaperSafetyState))]
[JsonSerializable(typeof(SurfaceSafetyState))]
internal sealed partial class RecoveryStateJsonContext : JsonSerializerContext;
