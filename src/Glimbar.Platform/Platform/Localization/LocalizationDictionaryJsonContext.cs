using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glimbar.Windowing;

[JsonSourceGenerationOptions(ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "Translations")]
internal sealed partial class LocalizationDictionaryJsonContext : JsonSerializerContext;
