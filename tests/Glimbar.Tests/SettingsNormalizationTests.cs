#nullable enable

using System.Text.Json;
using Glimbar;
using Glimbar.App;
using Glimbar.Core.Widgets;

namespace Glimbar.Tests;

public sealed class SettingsNormalizationTests
{
	private static AppSettings Read(string json) =>
		JsonSerializer.Deserialize(json, AppJsonSerializerContext.Default.AppSettings)
		?? throw new JsonException("Expected a settings object.");

	[Fact]
	public void Normalize_MissingFieldsUseDefaultsAndKeepExplicitValues()
	{
		var settings = Read("""
            { "SlimWhenCovered": false, "TopGap": 75, "Surface": "glass", "Language": "zh-Hant" }
            """).Normalize();

		Assert.False(settings.SlimWhenCovered);
		Assert.Equal(75, settings.TopGap);
		Assert.Equal("glass", settings.Surface);
		Assert.Equal("zh-Hans", settings.Language);
		Assert.Equal("lilac", settings.Accent);
		Assert.Equal("white", Read("""{ "Accent": "white" }""").Normalize().Accent);
		Assert.Equal(5, settings.NotificationSeconds);
		Assert.Empty(settings.Reminders);
		Assert.Null(settings.ChosenWidgets);
	}

	[Fact]
	public void Normalize_EverythingSearchDefaultsOnAndKeepsExplicitOff()
	{
		Assert.True(Read("{}").Normalize().EverythingSearch);
		Assert.False(Read("""{ "EverythingSearch": false }""").Normalize().EverythingSearch);
	}

	[Theory]
	[InlineData("wave")]
	[InlineData("pixels")]
	[InlineData("comet")]
	[InlineData("shape")]
	[InlineData("hearts")]
	public void Normalize_MovesLegacyDecoratedProgressBarToThePlainLineOnce(string legacy)
	{
		var migrated = Read($$"""{ "ProgressBar": "{{legacy}}" }""").Normalize();
		Assert.Equal("simple", migrated.ProgressBar);
		Assert.Equal(AppSettings.CurrentSettingsSchema, migrated.SettingsSchema);

		string json = JsonSerializer.Serialize(migrated with { ProgressBar = "hearts" }, AppJsonSerializerContext.Default.AppSettings);
		var explicitChoice = Read(json).Normalize();
		Assert.Equal("hearts", explicitChoice.ProgressBar);
	}

	[Fact]
	public void Serialize_DefaultSettingsKeepsThePersistedFieldNamesAndHotkeyDefaults()
	{
		string json = JsonSerializer.Serialize(new AppSettings(), AppJsonSerializerContext.Default.AppSettings);
		using var document = JsonDocument.Parse(json);
		JsonElement root = document.RootElement;

		Assert.Equal("black", root.GetProperty("Surface").GetString());
		Assert.Equal("lilac", root.GetProperty("Accent").GetString());
		Assert.Equal("last", root.GetProperty("OpenOn").GetString());
		Assert.Equal("Media", root.GetProperty("LastPanel").GetString());
		Assert.Equal(4455, root.GetProperty("ObsPort").GetInt32());
		Assert.Equal(47823, root.GetProperty("NotifyPort").GetInt32());
		Assert.Equal(new[] { "", "", "", "", "", "" },
			root.GetProperty("LaunchApps").EnumerateArray().Select(static item => item.GetString()!).ToArray());
		Assert.Equal(JsonValueKind.Null, root.GetProperty("ChosenWidgets").ValueKind);
		Assert.Equal(new[]
		{
			("toggle-card", "Ctrl+Alt+N"), ("play-pause", "Ctrl+Alt+P"), ("timer", "Ctrl+Alt+T"),
			("hide", "Ctrl+Alt+H"), ("mic-mute", "Ctrl+Alt+M"), ("obs-record", "Ctrl+Alt+R"),
			("output", "Ctrl+Alt+O"), ("color-pick", "Ctrl+Alt+C"), ("screenshot", "Ctrl+Alt+S"),
			("screen-record", "Ctrl+Alt+Shift+R"), ("chat-drawer", "Ctrl+Alt+Shift+C")
		}, root.GetProperty("Hotkeys").EnumerateArray()
			.Select(static item => (item.GetProperty("Action").GetString()!, item.GetProperty("Gesture").GetString()!))
			.ToArray());
		Assert.Equal(string.Empty, root.GetProperty("ObsPasswordProtected").GetString());
		Assert.False(root.TryGetProperty("ObsPassword", out _));
		Assert.False(root.TryGetProperty("OverlayItems", out _));
	}

	[Fact]
	public void Normalize_OnlyNullStringsFallBackToDefaults()
	{
		var settings = Read("""
            {
              "Surface": null, "Accent": "", "Motion": "  ", "MusicBackground": null,
              "WeatherLook": null, "Language": null, "ChatBackground": null, "ChatTextColor": null,
              "ReminderSound": null, "ChatBounds": null, "MediaSourceMode": null
            }
            """).Normalize();

		Assert.Equal("black", settings.Surface);
		Assert.Equal("", settings.Accent);
		Assert.Equal("  ", settings.Motion);
		Assert.Equal("album", settings.MusicBackground);
		Assert.Equal("minimal", settings.WeatherLook);
		Assert.Equal("auto", settings.Language);
		Assert.Equal("#0B0B0C", settings.ChatBackground);
		Assert.Equal("#F5F5F7", settings.ChatTextColor);
		Assert.Equal("repeat", settings.ReminderSound);
		Assert.Equal("", settings.ChatBounds);
		Assert.Equal("all", settings.MediaSourceMode);
	}

	[Fact]
	public void Normalize_NullCollectionsUseTheirOwnDefaultsAndIgnoresLegacyRating()
	{
		var settings = Read("""
            {
              "Rating": null, "Hotkeys": null, "LaunchApps": null, "ChosenWidgets": null,
              "Snippets": null, "Todos": null, "Reminders": null, "MicSwitchIds": null,
              "MediaSourceApps": null, "CustomAgents": null, "WebPins": null
            }
            """).Normalize();

		Assert.Equal<HotkeyBinding>(new AppSettings().Hotkeys, settings.Hotkeys);
		Assert.Equal(new[] { "", "", "", "", "", "" }, settings.LaunchApps);
		Assert.Null(settings.ChosenWidgets);
		Assert.Empty(settings.Snippets);
		Assert.Empty(settings.Todos);
		Assert.Empty(settings.Reminders);
		Assert.Empty(settings.MicSwitchIds);
		Assert.Empty(settings.MediaSourceApps);
		Assert.Empty(settings.CustomAgents);
		Assert.Empty(settings.WebPins);
	}

	[Fact]
	public void Normalize_MapsLegacyLanguageAndIgnoresLegacyRatingData()
	{
		var settings = Read("""
			{ "Surface": "glass", "Language": "zh-Hant", "Rating": { "DaysOfUse": 17, "HasRated": true } }
			""").Normalize();

		Assert.Equal("glass", settings.Surface);
		Assert.Equal("zh-Hans", settings.Language);
		string json = JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings);
		using var document = JsonDocument.Parse(json);
		Assert.False(document.RootElement.TryGetProperty("Rating", out _));
	}

	[Theory]
	[InlineData(-1, -1, 4455, 47823)]
	[InlineData(0, 23456, 4455, 23456)]
	[InlineData(443, 1023, 443, 47823)]
	[InlineData(1, 1024, 1, 1024)]
	[InlineData(443, 23456, 443, 23456)]
	[InlineData(65535, 65535, 65535, 65535)]
	[InlineData(65536, 65536, 4455, 47823)]
	public void Normalize_PortsHaveDifferentLowerBounds(int obs, int notify, int expectedObs, int expectedNotify)
	{
		var settings = new AppSettings { ObsPort = obs, NotifyPort = notify }.Normalize();

		Assert.Equal(expectedObs, settings.ObsPort);
		Assert.Equal(expectedNotify, settings.NotifyPort);
	}

	[Theory]
	[InlineData(-1, 1, 0, 2)]
	[InlineData(37, 8, 37, 8)]
	[InlineData(101, 16, 100, 15)]
	public void Normalize_ClampsBlurAndNotificationDuration(int blur, int seconds, int expectedBlur, int expectedSeconds)
	{
		var settings = new AppSettings { GlassBlur = blur, NotificationSeconds = seconds }.Normalize();

		Assert.Equal(expectedBlur, settings.GlassBlur);
		Assert.Equal(expectedSeconds, settings.NotificationSeconds);
	}

	[Theory]
	[InlineData("only", "only")]
	[InlineData("except", "except")]
	[InlineData("Only", "all")]
	[InlineData("unknown", "all")]
	public void Normalize_MediaSourceModeIsCaseSensitive(string mode, string expected)
	{
		Assert.Equal(expected, new AppSettings { MediaSourceMode = mode }.Normalize().MediaSourceMode);
	}

	[Fact]
	public void Normalize_FiltersBlankAppAndMicIdsButPreservesAgentNamesAndLauncherSlots()
	{
		var settings = Read("""
            {
              "MediaSourceApps": [null, "", "  ", " player ", "music", "music"],
              "PrivacyIgnoredApps": ["editor", null, "\t"],
              "MicSwitchIds": [" ", "mic-2", null, "mic-1"],
              "CustomAgents": [" Agent ", null, "", " Agent "],
              "HiddenWebSites": [null, "", "example.org"],
              "ChosenWidgets": [null, "timer", "date"],
              "LaunchApps": ["first", null, "third"]
            }
            """).Normalize();

		Assert.Equal(new[] { " player ", "music", "music" }, settings.MediaSourceApps);
		Assert.Equal(new[] { "editor" }, settings.PrivacyIgnoredApps);
		Assert.Equal(new[] { "mic-2", "mic-1" }, settings.MicSwitchIds);
		Assert.Equal(new[] { " Agent ", "", " Agent " }, settings.CustomAgents);
		Assert.Equal(new[] { "", "example.org" }, settings.HiddenWebSites);
		Assert.NotNull(settings.ChosenWidgets);
		Assert.Equal(new[] { "timer", "date" }, settings.ChosenWidgets);
		Assert.Equal(new[] { "first", "", "third" }, settings.LaunchApps);
	}

	[Fact]
	public void Normalize_ExplicitlyEmptyWidgetSelectionStaysEmpty()
	{
		var settings = Read("""{ "ChosenWidgets": [] }""").Normalize();

		Assert.NotNull(settings.ChosenWidgets);
		Assert.Empty(settings.ChosenWidgets);
	}

	[Fact]
	public void GetSelectedWidgets_UsesFourDefaultsWhenNoExplicitSelectionExists()
	{
		Assert.Equal(new[] { WidgetTiles.Date, WidgetTiles.Timer, WidgetTiles.Weather, WidgetTiles.Stats },
			new AppSettings().GetSelectedWidgets());
		Assert.Equal(new[] { WidgetTiles.Date, WidgetTiles.Weather },
			new AppSettings { ChosenWidgets = ["Date", "Weather"] }
				.GetSelectedWidgets());
	}

	[Fact]
	public void GetSelectedWidgets_UsesExplicitSelectionAndKeepsItUnique()
	{
		var settings = new AppSettings
		{
			ChosenWidgets = ["clock", "Timer", "clock", "unknown"]
		};

		Assert.Equal(new[] { WidgetTiles.Clock, WidgetTiles.Timer }, settings.GetSelectedWidgets());
		Assert.Empty(new AppSettings { ChosenWidgets = [] }.GetSelectedWidgets());
	}

	[Fact]
	public void Normalize_DropsIncompleteItemsAndRepairsTextWithoutChangingTheInput()
	{
		var original = Read("""
            {
              "Snippets": [null, {"Name":"no body"}, {"Text":"paste me"}],
              "Todos": [null, {"Text":"no id"}, {"Id":"todo-1", "Text":null, "Done":true}],
              "Reminders": [null, {"Text":"no id"}, {"Id":"rem-1", "Due":"2026-05-01T09:30:00Z"}]
            }
            """);

		var settings = original.Normalize();

		var snippet = Assert.Single(settings.Snippets);
		Assert.Equal("paste me", snippet.Text);
		Assert.Equal("", snippet.Name);
		var todo = Assert.Single(settings.Todos);
		Assert.Equal("todo-1", todo.Id);
		Assert.Equal("", todo.Text);
		Assert.True(todo.Done);
		var reminder = Assert.Single(settings.Reminders);
		Assert.Equal("rem-1", reminder.Id);
		Assert.Equal("", reminder.Text);
		Assert.Equal(new DateTimeOffset(2026, 5, 1, 9, 30, 0, TimeSpan.Zero), reminder.Due);
		Assert.Null(original.Snippets[2].Name);
		Assert.Null(original.Todos[2].Text);
		Assert.Null(original.Reminders[2].Text);
	}

	[Fact]
	public void Normalize_RequiresWidgetTileAndNonblankProcess()
	{
		var settings = Read("""
            {
              "DesktopWidgets": [null, {"X":1}, {"Tile":"clock", "X":3.5, "Y":6, "Size":80, "Text":"UTC"}],
              "AppRules": [null, {}, {"Process":"  "}, {"Process":"editor", "Behaviour":"Slim"}]
            }
            """).Normalize();

		var widget = Assert.Single(settings.DesktopWidgets);
		Assert.Equal("clock", widget.Tile);
		Assert.Equal(3.5, widget.X);
		Assert.Equal(6d, widget.Y);
		Assert.Equal(80, widget.Size);
		Assert.Equal("UTC", widget.Text);
		var rule = Assert.Single(settings.AppRules);
		Assert.Equal("editor", rule.Process);
		Assert.Equal(AppBehaviour.Slim, rule.Behaviour);
	}

	[Fact]
	public void Normalize_RepairsWebLabelsAndPreservesExtensionFlags()
	{
		var settings = Read("""
            {
              "WebPins": [null, {"Name":"no URL"}, {"Url":"https://example.org", "Icon":"star"},
                          {"Name":"Docs", "Url":"https://example.org/docs", "Icon":null},
                          {"Name":"Help", "Url":"https://example.org/help", "Icon":"book"}],
              "WebExtensions": [null, {"Folder":"missing-id"}, {"Id":"missing-folder"},
                                {"Id":"reader", "Folder":"ext", "Enabled":false, "Pinned":true}]
            }
            """).Normalize();

		Assert.Collection(settings.WebPins,
			pin => Assert.Equal(new WebPin("https://example.org", "https://example.org", "star"), pin),
			pin => Assert.Equal(new WebPin("Docs", "https://example.org/docs", ""), pin),
			pin => Assert.Equal(new WebPin("Help", "https://example.org/help", "book"), pin));
		var extension = Assert.Single(settings.WebExtensions);
		Assert.Equal("reader", extension.Name);
		Assert.Equal("ext", extension.Folder);
		Assert.False(extension.Enabled);
		Assert.True(extension.Pinned);
	}

	[Fact]
	public void AddMissingHotkeys_FillsAnExplicitlyEmptyListWithoutMutatingIt()
	{
		var normalized = Read("""{ "Hotkeys": [] }""").Normalize();
		Assert.Empty(normalized.Hotkeys);

		var filled = normalized.AddMissingHotkeys();

		Assert.Equal<HotkeyBinding>(new AppSettings().Hotkeys, filled.Hotkeys);
		Assert.Empty(normalized.Hotkeys);
		Assert.Same(filled, filled.AddMissingHotkeys());
	}

	[Fact]
	public void AddMissingHotkeys_ReportsOnlyBindingsAddedByThisPass()
	{
		var normalized = Read("""{ "Hotkeys": [{"Action":"toggle-card", "Gesture":"Ctrl+X"}] }""").Normalize();
		var reports = new List<IReadOnlyList<HotkeyBinding>>();

		AppSettings filled = normalized.AddMissingHotkeys(reports.Add);

		Assert.Equal(new[]
		{
			"play-pause", "timer", "hide", "mic-mute", "obs-record", "output", "color-pick",
			"screenshot", "screen-record", "chat-drawer"
		}, Assert.Single(reports).Select(static binding => binding.Action));
		Assert.Equal(11, filled.Hotkeys.Count);
		Assert.Same(filled, filled.AddMissingHotkeys(reports.Add));
		Assert.Single(reports);
	}

	[Fact]
	public void AddMissingHotkeys_MatchesActionsIgnoringCaseAndKeepsUserBindingsInOrder()
	{
		var normalized = Read("""
            {
              "Hotkeys": [
                null, {"Gesture":"invalid"},
                {"Action":"TOGGLE-CARD", "Gesture":"Ctrl+X"},
                {"Action":"Toggle-Card", "Gesture":"Ctrl+Y"},
                {"Action":"play-pause", "Gesture":null},
                {"Action":"custom", "Gesture":"Ctrl+Alt+T"}
              ]
            }
            """).Normalize();

		var filled = normalized.AddMissingHotkeys();

		Assert.Equal(new[]
		{
			("TOGGLE-CARD", "Ctrl+X"), ("Toggle-Card", "Ctrl+Y"), ("play-pause", ""), ("custom", "Ctrl+Alt+T"),
			("timer", "Ctrl+Alt+T"), ("hide", "Ctrl+Alt+H"), ("mic-mute", "Ctrl+Alt+M"),
			("obs-record", "Ctrl+Alt+R"), ("output", "Ctrl+Alt+O"), ("color-pick", "Ctrl+Alt+C"),
			("screenshot", "Ctrl+Alt+S"), ("screen-record", "Ctrl+Alt+Shift+R"), ("chat-drawer", "Ctrl+Alt+Shift+C")
		}, filled.Hotkeys.Select(key => (key.Action, key.Gesture)));
		Assert.Same(filled, filled.AddMissingHotkeys());
	}
}
