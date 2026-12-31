using System.IO;
using System.Text;
using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Runtime;
using Xunit;

namespace Glimbar.Tests;

public sealed class SettingsTransferTests
{
	private static MemoryStream FileWith(string settings) =>
		new(Encoding.UTF8.GetBytes($$"""{"format":"Glimbar.preferences/1","settings":{{settings}} }"""));

	[Fact]
	public void OnlyPortableScalarsRoundTripAndPreviewPreservesLocalData()
	{
		var source = new AppSettings
		{
			Language = "zh-Hans", Shape = IslandShape.Notch, ReduceMotion = true, ProgressBar = "hearts",
			TaskbarPanelStyle = "windows", TaskbarSurface = "transparent",
			MacMenuBar = true, MenuBarTransparent = true, MenuBarGlassTone = "dark", MenuBarBatteryPercent = "always", MenuBarShowAppName = false,
			MenuBarCoexistence = "custom", MenuBarShowTray = false, MenuBarShowClock = false, MenuBarShowNotifications = false,
			MenuBarMonochromeTray = false, MenuBarTrayLimit = 0,
			MenuBarShowNetwork = false, MenuBarShowBluetooth = false, MenuBarShowVolume = false,
			MenuBarShowBattery = false, MenuBarShowDate = false, MenuBarShowWeekday = false,
			Size = 110, AccentCustom = "#AABBCC", ProxyController = "private-controller", ProxySecretProtected = "private-secret",
			PhotosFolder = @"D:\private-path", NoteText = "private-note", IdlePetName = "private-name",
			Snippets = [new("private-label", "private-content")], CalendarIcsUrl = "private-calendar",
			WeatherLocation = "private-location", WeatherLatitude = 1.2, WeatherLongitude = 3.4,
			WindowsNotificationMirror = true, ClipboardEnabled = true, CameraEnabled = false, ShowLyrics = true,
			CustomAgents = ["private-agent"], LaunchApps = ["private-app"], PinnedShelfPaths = ["private-file"]
		};
		var target = new AppSettings { Language = "en", NoteText = "local", ProxySecretProtected = "secret",
			Snippets = [new("local", "snippet")], HigherContrast = true };
		byte[] bytes = AppSettings.Transfer.Export(source);
		Assert.DoesNotContain("private-", Encoding.UTF8.GetString(bytes));
		using var document = JsonDocument.Parse(bytes);
		var values = document.RootElement.GetProperty("settings");
		foreach (string name in new[] { "WindowsNotificationMirror", "ClipboardEnabled", "CameraEnabled", "ShowLyrics", "WeatherLatitude",
			"WeatherLongitude", "ProxySecretProtected", "Hotkeys", "NoteText", "PhotosFolder", "Snippets", "HasSeenReplayGlassBox" })
			Assert.False(values.TryGetProperty(name, out _), name);
		Assert.All(values.EnumerateObject(), item => Assert.False(item.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array));
		var preview = AppSettings.Transfer.Preview(target, new MemoryStream(bytes));
		Assert.Same(target, preview.Original);
		Assert.Equal("en", target.Language);
		Assert.Contains(preview.Changes, change => change.Title == "Language" && (string?)change.After == "zh-Hans");
		Assert.Contains(preview.Changes, change => change.Title == "Enable menu bar" && change.After is true);
		var updated = preview.Updated;
		Assert.Equal("windows", updated.TaskbarPanelStyle);
		Assert.True(updated.MacMenuBar);
		Assert.Equal("transparent", updated.TaskbarSurface);
		Assert.True(updated.MenuBarTransparent);
		Assert.Equal("custom", updated.MenuBarCoexistence);
		Assert.False(updated.MenuBarShowTray);
		Assert.False(updated.MenuBarMonochromeTray);
		Assert.Equal(0, updated.MenuBarTrayLimit);
		Assert.False(updated.MenuBarShowClock);
		Assert.False(updated.MenuBarShowNotifications);
		Assert.Equal("dark", updated.MenuBarGlassTone);
		Assert.Equal("always", updated.MenuBarBatteryPercent);
		Assert.False(updated.MenuBarShowAppName);
		Assert.False(updated.MenuBarShowNetwork);
		Assert.False(updated.MenuBarShowBluetooth);
		Assert.False(updated.MenuBarShowVolume);
		Assert.False(updated.MenuBarShowBattery);
		Assert.False(updated.MenuBarShowDate);
		Assert.False(updated.MenuBarShowWeekday);
		Assert.Equal(IslandShape.Notch, updated.Shape);
		Assert.Equal("#AABBCC", updated.AccentCustom);
		Assert.True(updated.ReduceMotion);
		Assert.Null(updated.HigherContrast);
		Assert.Equal(110, updated.Size);
		Assert.Equal("hearts", updated.ProgressBar);
		Assert.Same(target.Snippets, updated.Snippets);
		Assert.Equal("local", updated.NoteText);
		Assert.Equal("secret", updated.ProxySecretProtected);
		Assert.False(updated.ClipboardEnabled);
		Assert.False(updated.ShowLyrics);
		Assert.Empty(AppSettings.Transfer.Preview(updated, new MemoryStream(bytes)).Changes);
	}

	[Fact]
	public void MenuBarUpgradeDoesNotActivateDormantSettingsOrLoseEnabledLayouts()
	{
		var dormant = AppSettings.ParseStoredJson("""{"CustomTaskbar":false,"MacMenuBar":true,"MenuBarShowNetwork":false}""")!;
		Assert.False(dormant.MacMenuBar);
		Assert.False(dormant.MenuBarTransparent);
		Assert.False(dormant.MenuBarShowNetwork);
		Assert.Equal("smart", dormant.MenuBarCoexistence);
		Assert.Equal(-1, dormant.MenuBarTrayLimit);
		var dock = AppSettings.ParseStoredJson("""{"CustomTaskbar":true,"MacMenuBar":true}""")!;
		Assert.True(dock.MacMenuBar && dock.CustomTaskbar);
		var native = AppSettings.ParseStoredJson("""{"MacMenuBar":true,"MenuBarCoexistence":"smart","MenuBarTransparent":true}""")!;
		Assert.True(native.MacMenuBar && !native.CustomTaskbar);
		Assert.True(native.MenuBarTransparent);
	}

	[Fact]
	public void PartialFileUsesAppLimitsWithoutChangingUnspecifiedPreferences()
	{
		var original = new AppSettings { Language = "zh-Hans", FocusMinutes = 50, HigherContrast = true };
		using var file = FileWith("""{"OpenSize":9999,"GlassBlur":-200,"BreakMinutes":500,"OverlayHoverDelayMs":9000,"MenuBarTrayLimit":999}""");
		var updated = AppSettings.Transfer.Preview(original, file).Updated;
		Assert.Equal(original with { OpenSize = AppSettings.MaxOpenSize, GlassBlur = 0, BreakMinutes = 60, OverlayHoverDelayMs = 1500,
			MenuBarTrayLimit = AppSettings.MaxMenuBarTrayLimit }, updated);
		Assert.DoesNotContain("private-", Encoding.UTF8.GetString(AppSettings.Transfer.Export(original with
			{ Motion = "private-free-text", AccentCustom = "private-free-text", Language = "private-free-text", IdlePetColor = "private-free-text" })));
	}

	[Theory]
	[InlineData("{}")]
	[InlineData("""{"Size":110,"ProxySecretProtected":"abc"}""")]
	[InlineData("""{"Size":110,"ShowLyrics":true}""")]
	[InlineData("""{"WindowsNotificationMirror":true}""")]
	[InlineData("""{"Size":110,"Size":100}""")]
	[InlineData("""{"Language":"unlisted"}""")]
	[InlineData("""{"TaskbarPanelStyle":"invalid"}""")]
	[InlineData("""{"MenuBarGlassTone":"unknown"}""")]
	[InlineData("""{"MenuBarCoexistence":"invalid"}""")]
	[InlineData("""{"MenuBarBatteryPercent":"invalid"}""")]
	[InlineData("""{"Size":"100"}""")]
	[InlineData("""{"Surface":"private-text"}""")]
	[InlineData("""{"Shape":999}""")]
	[InlineData("""{"AccentCustom":null}""")]
	public void RejectsInvalidOrNonPortableFields(string content)
	{
		using var file = FileWith(content);
		var error = Record.Exception(() => AppSettings.Transfer.Preview(new(), file));
		Assert.True(error is JsonException or InvalidDataException, error?.ToString());
	}

	[Fact]
	public void RejectsNonExportFilesAndWrongVersions()
	{
		foreach (string raw in new[] { "", "{}", new string(' ', 65537), """{"format":1,"settings":{"Size":100}}""",
			"""{"format":"Glimbar.preferences/2","settings":{"Size":100}}""" })
			Assert.Throws<InvalidDataException>(() => AppSettings.Transfer.Preview(new(), new MemoryStream(Encoding.UTF8.GetBytes(raw))));
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void ControllerCommitsOnlyAfterAtomicPromotionAndRejectsStaleReviews(bool failReplace, bool laterEdit)
	{
		var folder = Directory.CreateTempSubdirectory();
		try
		{
			string path = Path.Combine(folder.FullName, "settings.json");
			var original = new AppSettings { Size = 100, NoteText = "local", ProxySecretProtected = "preserve", ShowLyrics = true };
			var store = new SettingsStore(path);
			Assert.True(store.TrySave(original));
			string export = Path.Combine(folder.FullName, "export.json");
			SettingsStore.Export(export, original with { Size = 110, ShowLyrics = false });
			using var file = File.OpenRead(export);
			var preview = AppSettings.Transfer.Preview(original, file);
			if (failReplace) store = new SettingsStore(path)
			{
				ReplaceFile = (_, target, backup) => { File.Move(target, backup); throw new IOException(); }
			};
			bool saved = false;
			using (var runtime = new RuntimeSettingsStore(original, () => { }, store.TrySave))
			using (var stage = store.StageImport(preview))
			{
				Assert.Equal(100, store.Load().Size);
				runtime.Set(original with { ActiveScene = "meeting" });
				if (laterEdit) runtime.QueueEdit(current => current with { NoteText = "newer edit" });
				runtime.QueueEdit(current =>
				{
					var imported = runtime.TryCommitImport(current, stage);
					saved = imported != null;
					return imported ?? current;
				});
				Assert.True(runtime.ApplyPending(out _, out var next));
				Assert.Equal("meeting", next.ActiveScene);
				Assert.Equal(!failReplace && !laterEdit, saved);
				Assert.Equal(saved ? 110 : 100, next.Size);
				Assert.Equal(laterEdit ? "newer edit" : "local", next.NoteText);
			}
			var reopened = new SettingsStore(path).Load();
			Assert.Equal(saved ? 110 : 100, reopened.Size);
			Assert.Equal(laterEdit ? "newer edit" : "local", reopened.NoteText);
			Assert.Equal("preserve", reopened.ProxySecretProtected);
			Assert.True(reopened.ShowLyrics);
			if (saved) Assert.Equal(100, new SettingsStore(path + ".bak").Load().Size);
			Assert.Empty(folder.GetFiles("*.stage"));
			Assert.False(File.Exists(path + ".tmp"));
		}
		finally { folder.Delete(recursive: true); }
	}
}
