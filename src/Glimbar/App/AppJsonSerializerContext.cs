using System.Text.Json.Serialization;
using Glimbar.Core.Motion;

namespace Glimbar.App;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(IslandMonitorPlacement))]
[JsonSerializable(typeof(Features.Diagnostics.FrameTimingReport))]
internal sealed partial class AppJsonSerializerContext : JsonSerializerContext;
