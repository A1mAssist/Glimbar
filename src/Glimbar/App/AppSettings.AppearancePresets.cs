using System;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	public AppearancePreset? DayAppearance { get; set; }
	public AppearancePreset? NightAppearance { get; set; }
	public bool ScheduleAppearance { get; set; }
	public int DayStartHour { get; set; } = 7;
	public int NightStartHour { get; set; } = 19;

	internal AppearancePreset? AppearanceAt(int hour) =>
		hour >= DayStartHour && hour < NightStartHour ? DayAppearance : NightAppearance;
}

// A look never restores app paths, widget content, screen coordinates or permissions.
public sealed record AppearancePreset(string Surface, string Accent, string AccentCustom, int GlassBlur,
	IslandShape Shape, int Size, int OpenSize, int CornerRoundness, string Visualizer, string VisualizerColor,
	string MusicBackground, string ProgressBar, string TaskbarStyle, int TaskbarScale, int TaskbarIconScale,
	bool TaskbarDock, bool TaskbarTrayDock, int TaskbarDockSize, string WeatherLook, string ClockStyle,
	string DayClockColor, string DayClockStyle, int DayClockSize, bool DesktopSnow, string TaskbarSurface = "inherit")
{
	internal static AppearancePreset Capture(AppSettings s) => new(s.Surface, s.Accent, s.AccentCustom,
		s.GlassBlur, s.Shape, s.Size, s.OpenSize, s.CornerRoundness, s.Visualizer, s.VisualizerColor,
		s.MusicBackground, s.ProgressBar, s.TaskbarStyle, s.TaskbarScale, s.TaskbarIconScale,
		s.TaskbarDock, s.TaskbarTrayDock, s.TaskbarDockSize, s.WeatherLook, s.ClockStyle,
		s.DayClockColor, s.DayClockStyle, s.DayClockSize, s.DesktopSnow, s.TaskbarSurface);

	internal bool Supported => ThemePalette.SurfaceOptions.Any(option => option.Key == Surface);

	internal AppSettings Apply(AppSettings s) => !Supported ? s : s with
	{
		Surface = Surface,
		Accent = ThemePalette.AccentOptions.Any(option => option.Key == Accent) ? Accent : ThemePalette.DefaultAccentKey,
		AccentCustom = ThemePalette.NormalizeCustomAccent(AccentCustom),
		GlassBlur = VolumeBlurMapper.ClampGlassBlur(GlassBlur),
		Shape = Enum.IsDefined(Shape) ? Shape : s.Shape,
		Size = Math.Clamp(Size, AppSettings.MinSize, AppSettings.MaxSize),
		OpenSize = Math.Clamp(OpenSize, AppSettings.MinOpenSize, AppSettings.MaxOpenSize),
		CornerRoundness = Math.Clamp(CornerRoundness, 0, 100),
		Visualizer = Visualizer ?? s.Visualizer, VisualizerColor = VisualizerColor ?? s.VisualizerColor,
		MusicBackground = MusicBackground ?? s.MusicBackground, ProgressBar = ProgressBar ?? s.ProgressBar,
		TaskbarStyle = TaskbarStyle ?? s.TaskbarStyle,
		TaskbarSurface = AppSettings.NormalizeTaskbarSurface(TaskbarSurface),
		TaskbarScale = AppSettings.NormalizeTaskbarScale(TaskbarScale),
		TaskbarIconScale = AppSettings.NormalizeTaskbarIconScale(TaskbarIconScale),
		TaskbarDock = TaskbarDock, TaskbarTrayDock = TaskbarTrayDock,
		TaskbarDockSize = Math.Clamp(TaskbarDockSize, 110, 170),
		WeatherLook = WeatherStyleSetting.FormatStyle(WeatherStyleSetting.ParseStyle(WeatherLook)),
		ClockStyle = WidgetTypeRules.NormalizeClockStyle(ClockStyle),
		DayClockColor = DatePartFormatter.NormalizeColor(DayClockColor),
		DayClockStyle = DatePartFormatter.NormalizeStyle(DayClockStyle),
		DayClockSize = DatePartFormatter.ClampSize(DayClockSize), DesktopSnow = DesktopSnow
	};
}
