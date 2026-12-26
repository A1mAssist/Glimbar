using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glimbar.App;

// A workspace describes existing windows, never commands, document titles or screenshots.
internal sealed record TaskViewPlacement(long Handle, uint Pid, long Started, string Device, uint Dpi,
	int X, int Y, int Width, int Height, bool Minimized, bool Maximized)
{
	internal bool Matches(nint handle, uint pid, long started) =>
		Handle != 0 && Handle == handle && Pid != 0 && Pid == pid && Started > 0 && Started == started;
}

public sealed partial record AppSettings
{
	[JsonInclude, JsonConverter(typeof(WorkspaceConverter))]
	internal TaskViewPlacement[] WindowWorkspace { get; set; } = [];

	internal sealed class WorkspaceConverter : JsonConverter<TaskViewPlacement[]>
	{
		public override bool HandleNull => true;

		public override TaskViewPlacement[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			using var document = JsonDocument.ParseValue(ref reader);
			if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
			List<TaskViewPlacement> result = [];
			HashSet<long> seen = [];
			foreach (var entry in document.RootElement.EnumerateArray())
			{
				try
				{
					var saved = entry.Deserialize(AppJsonSerializerContext.Default.TaskViewPlacement);
					if (saved is { Handle: not 0, Pid: > 0, Started: > 0, Device.Length: > 0,
						Dpi: > 0, Width: > 0, Height: > 0 } && seen.Add(saved.Handle)) result.Add(saved);
				}
				catch (JsonException) { } // One malformed window must not invalidate other settings.
			}
			return result.ToArray();
		}

		public override void Write(Utf8JsonWriter writer, TaskViewPlacement[] value, JsonSerializerOptions options)
		{
			writer.WriteStartArray();
			foreach (var saved in value)
				JsonSerializer.Serialize(writer, saved, AppJsonSerializerContext.Default.TaskViewPlacement);
			writer.WriteEndArray();
		}
	}
}
