using System.Text.Json.Serialization;

namespace Glimbar.App;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppJsonSerializerContext : JsonSerializerContext;
