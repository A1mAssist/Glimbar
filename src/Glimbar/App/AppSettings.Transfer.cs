using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	internal sealed record PreferenceChange(string Title, object? Before, object? After);
	internal sealed record ImportPreview(AppSettings Original, AppSettings Updated, IReadOnlyList<PreferenceChange> Changes);

	internal static class Transfer
	{
		private const string Format = "Glimbar.preferences/1";
		private const int MaxBytes = 64 * 1024;

		// Opt in individual scalar preferences, never a settings object, preset, path or user-entered text.
		private static readonly Dictionary<string, string> Titles = new(StringComparer.Ordinal)
		{
			[nameof(Language)] = "Language",
			[nameof(WindowTextSize)] = "Text size",
			[nameof(HigherContrast)] = "Higher contrast text",
			[nameof(ReduceMotion)] = "Reduce motion",
			[nameof(LongerNotices)] = "Keep notices longer",
			[nameof(Surface)] = "Surface style",
			[nameof(Accent)] = "Accent",
			[nameof(AccentCustom)] = "Custom colour",
			[nameof(GlassBlur)] = "Glass blur",
			[nameof(Shape)] = "Shape",
			[nameof(Size)] = "Size",
			[nameof(OpenSize)] = "Open size",
			[nameof(TopGap)] = "Distance from top",
			[nameof(CornerRoundness)] = "Corners",
			[nameof(Motion)] = "Motion",
			[nameof(AnimationSpeed)] = "Animation speed",
			[nameof(OledPixelShift)] = "OLED pixel shift",
			[nameof(Visualizer)] = "Visualizer",
			[nameof(VisualizerColor)] = "Visualizer colour",
			[nameof(MusicBackground)] = "Background",
			[nameof(ProgressBar)] = "Progress bar",
			[nameof(IdleShows)] = "When resting, show",
			[nameof(IdlePet)] = "Pet",
			[nameof(IdlePetColor)] = "Pet colour",
			[nameof(HoverDelayMs)] = "Open delay",
			[nameof(SlimHoverDelayMs)] = "Slim strip delay",
			[nameof(OverlayHoverDelayMs)] = "Overlay delay",
			[nameof(ReverseIslandScroll)] = "Reverse scrolling on the island",
			[nameof(TitleInPill)] = "Song title in the closed pill",
			[nameof(TaskbarScale)] = "Taskbar scale",
			[nameof(TaskbarPanelStyle)] = "System panel style",
			[nameof(TaskbarSurface)] = "Taskbar background",
			[nameof(TaskbarIconScale)] = "Icon proportion",
			[nameof(TaskbarDockSize)] = "Dock size",
			[nameof(TaskbarDock)] = "Dock effect",
			[nameof(TaskbarTrayDock)] = "Magnify the tray, input and clock",
			[nameof(MacMenuBar)] = "Enable menu bar",
			[nameof(MenuBarCoexistence)] = "With Windows taskbar",
			[nameof(MenuBarTransparent)] = "Transparent menu bar",
			[nameof(MenuBarGlassTone)] = "Dropdown appearance",
			[nameof(MenuBarShowAppName)] = "Show active app name",
			[nameof(MenuBarShowTray)] = "Show system tray",
			[nameof(MenuBarMonochromeTray)] = "Monochrome tray icons",
			[nameof(MenuBarTrayLimit)] = "Tray icon limit",
			[nameof(MenuBarShowClock)] = "Show clock",
			[nameof(MenuBarShowNotifications)] = "Show notification bell",
			[nameof(MenuBarShowNetwork)] = "Show network",
			[nameof(MenuBarShowBluetooth)] = "Show Bluetooth",
			[nameof(MenuBarShowVolume)] = "Show volume",
			[nameof(MenuBarShowBattery)] = "Show battery",
			[nameof(MenuBarBatteryPercent)] = "Battery percentage",
			[nameof(MenuBarShowDate)] = "Show date",
			[nameof(MenuBarShowWeekday)] = "Show weekday",
			[nameof(TaskbarClockSeconds)] = "Show seconds",
			[nameof(LaunchpadIconSize)] = "Icon size",
			[nameof(ClockStyle)] = "Clock style",
			[nameof(TimeFormat)] = "Time format",
			[nameof(WeatherFahrenheit)] = "Fahrenheit",
			[nameof(FocusMinutes)] = "Focus minutes",
			[nameof(BreakMinutes)] = "Break minutes"
		};

		private static readonly JsonPropertyInfo[] Fields = AppJsonSerializerContext.Default.AppSettings.Properties
			.Where(field => Titles.ContainsKey(field.Name)).ToArray();

		private static AppSettings NormalizePreferences(AppSettings source)
		{
			var safe = new AppSettings { SettingsSchema = CurrentSettingsSchema };
			foreach (var field in Fields) field.Set!(safe, field.Get!(source));
			safe = safe.Normalize();
			return safe with
			{
				WindowTextSize = safe.WindowTextSize is 1 or 1.15 or 1.3 or 1.5 or 1.75 ? safe.WindowTextSize : 0,
				Surface = ThemePalette.SurfaceOptions.Any(item => item.Key == safe.Surface) ? safe.Surface : ThemePalette.DefaultSurfaceKey,
				Accent = ThemePalette.AccentOptions.Any(item => item.Key == safe.Accent) ? safe.Accent : ThemePalette.DefaultAccentKey,
				AccentCustom = ThemePalette.NormalizeCustomAccent(safe.AccentCustom),
				Shape = Enum.IsDefined(safe.Shape) ? safe.Shape : IslandShape.Island,
				Size = Math.Clamp(safe.Size, MinSize, MaxSize),
				OpenSize = Math.Clamp(safe.OpenSize, MinOpenSize, MaxOpenSize),
				TopGap = Math.Clamp(safe.TopGap, MinTopGap, MaxTopGap),
				CornerRoundness = Math.Clamp(safe.CornerRoundness, 0, 100),
				Motion = safe.Motion is "fluid" or "saver" ? safe.Motion : "balanced",
				AnimationSpeed = safe.AnimationSpeed is "relaxed" or "quick" ? safe.AnimationSpeed : "normal",
				Visualizer = safe.Visualizer == "bars" ? "bars" : "pixels",
				MusicBackground = safe.MusicBackground == "plain" ? "plain" : "album",
				ProgressBar = LyricStyleCatalog.NormalizeStyle(safe.ProgressBar),
				HoverDelayMs = Math.Clamp(safe.HoverDelayMs, 0, 1500),
				TaskbarDockSize = Math.Clamp(safe.TaskbarDockSize, 110, 170),
				TimeFormat = safe.TimeFormat is "12h" or "24h" ? safe.TimeFormat : "system",
				FocusMinutes = Math.Clamp(safe.FocusMinutes, 1, 180),
				BreakMinutes = Math.Clamp(safe.BreakMinutes, 1, 60)
			};
		}

		internal static byte[] Export(AppSettings settings)
		{
			var portable = NormalizePreferences(settings);
			using var output = new MemoryStream();
			using (var writer = new Utf8JsonWriter(output, new() { Indented = true }))
			{
				writer.WriteStartObject();
				writer.WriteString("format", Format);
				writer.WriteStartObject("settings");
				foreach (var field in Fields)
				{
					writer.WritePropertyName(field.Name);
					JsonSerializer.Serialize(writer, field.Get!(portable), field.PropertyType, AppJsonSerializerContext.Default);
				}
				writer.WriteEndObject();
				writer.WriteEndObject();
			}
			return output.ToArray();
		}

		internal static ImportPreview Preview(AppSettings current, Stream input)
		{
			if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException();
			using var document = JsonDocument.Parse(input, new() { MaxDepth = 3, AllowDuplicateProperties = false });
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2 ||
				!root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || !format.ValueEquals(Format) ||
				!root.TryGetProperty("settings", out var values) || values.ValueKind != JsonValueKind.Object ||
				values.GetPropertyCount() == 0 || values.EnumerateObject().Any(item => !Titles.ContainsKey(item.Name)))
				throw new InvalidDataException();

			var incoming = values.Deserialize(AppJsonSerializerContext.Default.AppSettings) ?? throw new InvalidDataException();
			var normalized = NormalizePreferences(incoming);
			var updated = current with { };
			var changes = new List<PreferenceChange>();
			foreach (var field in Fields)
			{
				if (!values.TryGetProperty(field.Name, out _)) continue;
				object? before = field.Get!(current), after = field.Get(normalized);
				// Do not silently turn a malformed option or arbitrary text into a default preference.
				if ((field.PropertyType == typeof(string) || field.PropertyType.IsEnum) && !Equals(field.Get(incoming), after))
					throw new InvalidDataException();
				if (Equals(before, after)) continue;
				field.Set!(updated, after);
				changes.Add(new(Titles[field.Name], before, after));
			}
			return new(current, updated, changes);
		}
	}
}
