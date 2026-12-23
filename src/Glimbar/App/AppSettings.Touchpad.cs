using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Glimbar.Core.Input;
using GestureMap = System.Collections.Generic.Dictionary<(int Fingers, Glimbar.Core.Input.TouchpadDirection Direction), Glimbar.Core.Input.TouchpadAction>;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	[JsonInclude, JsonConverter(typeof(GestureMapConverter))]
	internal GestureMap TouchpadActions { get; set; } = [];

	public TouchpadAction GestureAction(int fingers, TouchpadDirection direction)
	{
		if (fingers is not (3 or 4)) return TouchpadAction.None;
		if (TouchpadActions.TryGetValue((fingers, direction), out var action)) return action;
		return direction switch
		{
			TouchpadDirection.Up => TouchpadAction.Overview,
			TouchpadDirection.Down => TouchpadAction.ShowDesktop,
			TouchpadDirection.Left or TouchpadDirection.Right => fingers == 3 ? TouchpadAction.SwitchWindows : TouchpadAction.SwitchDesktops,
			TouchpadDirection.Tap => fingers == 3 ? TouchpadAction.Search : TouchpadAction.Notifications,
			_ => TouchpadAction.None
		};
	}

	internal static bool SupportsGesture(TouchpadDirection direction, TouchpadAction action) =>
		action is not (TouchpadAction.SwitchWindows or TouchpadAction.SwitchDesktops)
		|| direction is TouchpadDirection.Left or TouchpadDirection.Right;

	internal AppSettings WithGestureAction(int fingers, TouchpadDirection direction, TouchpadAction action)
	{
		if (fingers is not (3 or 4) || !Enum.IsDefined(direction) || !Enum.IsDefined(action) || !SupportsGesture(direction, action))
			return this;
		return this with { TouchpadActions = new GestureMap(TouchpadActions) { [(fingers, direction)] = action } };
	}

	// Ignore malformed overrides individually so one unknown action cannot invalidate the settings file.
	internal sealed class GestureMapConverter : JsonConverter<GestureMap>
	{
		public override bool HandleNull => true;

		public override GestureMap Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			using var document = JsonDocument.ParseValue(ref reader);
			GestureMap map = [];
			if (document.RootElement.ValueKind != JsonValueKind.Object) return map;
			foreach (var direction in Enum.GetValues<TouchpadDirection>())
			{
				for (int fingers = 3; fingers <= 4; fingers++)
				{
					if (!document.RootElement.TryGetProperty($"{fingers}{direction}", out var value)
						|| value.ValueKind != JsonValueKind.String) continue;
					string? name = value.GetString();
					if (Enum.TryParse(name, out TouchpadAction action) && Enum.GetName(action) == name
						&& SupportsGesture(direction, action))
						map[(fingers, direction)] = action;
				}
			}
			return map;
		}

		public override void Write(Utf8JsonWriter writer, GestureMap map, JsonSerializerOptions options)
		{
			writer.WriteStartObject();
			foreach (var (key, action) in map)
				writer.WriteString($"{key.Fingers}{key.Direction}", action.ToString());
			writer.WriteEndObject();
		}
	}

	internal sealed class OptInConverter : JsonConverter<bool>
	{
		public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			bool enabled = reader.TokenType == JsonTokenType.True;
			reader.Skip();
			return enabled;
		}

		public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) => writer.WriteBooleanValue(value);
	}
}
