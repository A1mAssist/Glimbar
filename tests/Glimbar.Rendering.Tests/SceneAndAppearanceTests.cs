using System.Text.Json;
using Glimbar.App;
using Xunit;

namespace Glimbar.Tests;

public sealed class SceneAndAppearanceTests
{
	[Fact]
	public void SceneChangesDoNotRewriteUserPreferences()
	{
		var settings = new AppSettings { TaskbarAutoHide = false, SceneMode = "auto", ActiveScene = "presentation",
			DesktopWidgets = [new DesktopWidget("Clock", 40, 30)] };
		Assert.True(settings.SceneSilenceNotifications && settings.SceneHideNotificationBody && settings.SceneAutoHideTaskbar);
		Assert.Empty(settings.SceneDesktopWidgets);
		Assert.Same(settings.DesktopWidgets, (settings with { ActiveScene = "off" }).SceneDesktopWidgets);
		var stored = RoundTrip(settings);
		Assert.Equal("Clock", Assert.Single(stored.SceneDesktopWidgets).Tile);
		Assert.Equal("auto", stored.SceneMode);
		Assert.Equal("off", stored.ActiveScene);
		Assert.False(stored.TaskbarAutoHide || stored.WindowsNotificationHideBody || stored.SceneSilenceNotifications);
		Assert.Equal("off", AppSettings.ParseStoredJson("{}")!.SceneMode);
		Assert.Equal("off", RoundTrip(settings with { SceneMode = "future" }).SceneMode);
	}

	[Fact]
	public void PresentationWinsOverGameCallAndFocusWithoutMistakingFullScreenVideoForSlides()
	{
		Assert.False(AppSettings.IsSlideShow("chrome.exe", true));
		Assert.False(AppSettings.IsSlideShow("powerpnt", false));
		Assert.True(AppSettings.IsSlideShow("POWERPNT.EXE", true));
		Assert.Equal("presentation", AppSettings.ResolveScene("auto", true, true, true, true));
		Assert.Equal("game", AppSettings.ResolveScene("auto", false, true, true, true));
		Assert.Equal("meeting", AppSettings.ResolveScene("auto", false, false, true, true));
		Assert.Equal("work", AppSettings.ResolveScene("auto", false, false, false, true));
		Assert.Equal("off", AppSettings.ResolveScene("auto", false, false, false, false));
		Assert.Equal("off", AppSettings.ResolveScene("off", true, true, true, true));
		Assert.Equal("meeting", AppSettings.ResolveScene("meeting", true, true, false, true));
	}

	[Fact]
	public void ScheduleSurvivesRestartAndOnlyAppliesAppearance()
	{
		var settings = new AppSettings { SettingsSchema = AppSettings.CurrentSettingsSchema, DayStartHour = 8, NightStartHour = 21 };
		var day = AppearancePreset.Capture(settings with { Surface = "glass", TaskbarSurface = "transparent", GlassBlur = 58, TaskbarScale = 110,
			DayClockSize = 250, WeatherLook = "colourful", NoteText = "private", ProxySecretProtected = "private" });
		var night = AppearancePreset.Capture(settings with { Surface = "pureblack", Accent = "green" });
		var stored = RoundTrip(settings with { DayAppearance = day, NightAppearance = night, ScheduleAppearance = true });
		Assert.True(stored.ScheduleAppearance);
		Assert.Equal(night, stored.AppearanceAt(7));
		Assert.Equal(day, stored.AppearanceAt(8));
		Assert.Equal(day, stored.AppearanceAt(20));
		Assert.Equal(night, stored.AppearanceAt(21));
		var applied = stored.AppearanceAt(8)!.Apply(stored);
		Assert.Equal(day, AppearancePreset.Capture(applied));
		Assert.Empty(applied.ProxySecretProtected);
		Assert.Empty(applied.NoteText);
		Assert.False(RoundTrip(stored with { DayAppearance = null }).ScheduleAppearance);
		var unknown = day with { Surface = "unsupported" };
		Assert.Same(stored, unknown.Apply(stored));
		Assert.False(RoundTrip(stored with { NightAppearance = unknown }).ScheduleAppearance);
	}

	private static AppSettings RoundTrip(AppSettings settings) => AppSettings.ParseStoredJson(
		JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings))!;
}
