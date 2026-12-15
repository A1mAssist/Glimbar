using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class GlimbarLocalizationTests : IDisposable
{
	private readonly string _originalLanguage = GlimbarLocalization.CurrentLanguage.Code;

	public void Dispose() => GlimbarLocalization.SetLanguage(_originalLanguage);

	[Theory]
	[InlineData("Clock@2", false)]
	[InlineData("Weather", false)]
	[InlineData("Todo", true)]
	public async Task ExistingWidgetMenusKeepTheirGesturesAcrossLanguageChanges(string tile, bool ctrl)
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			GlimbarLocalization.SetLanguage("en");
			var steps = new List<int>();
			string? style = null;
			var window = IslandWindowHost.CreateDesktopWidgetWindow(tile, _ => { }, _ => { }, (_, _) => { },
				(_, _) => { }, (_, step) => steps.Add(step), (_, _) => { }, _ => { }, key => style = key, _ => { });
			var menu = window.ContextMenu;
			string initialStyle = IslandWindowHost.ClockStyle;
			try
			{
				if (tile == "Clock@2") IslandWindowHost.ClockStyle = "date";
				foreach (bool chinese in new[] { true, false })
				{
					GlimbarLocalization.SetLanguage(chinese ? "zh-Hans" : "en");
					menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
					var items = menu.Items.OfType<MenuItem>().ToArray();
					Assert.Equal(chinese ? "放大" : "Bigger", items[0].Header);
					Assert.Equal(chinese ? "缩小" : "Smaller", items[1].Header);
					Assert.Equal((ctrl ? "Ctrl+" : "") + (chinese ? "向上滚动" : "Scroll up"), items[0].InputGestureText);
					Assert.Equal((ctrl ? "Ctrl+" : "") + (chinese ? "向下滚动" : "Scroll down"), items[1].InputGestureText);
					items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
					items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
					Assert.Equal(chinese ? "小组件设置" : "Widget settings", items[^2].Header);
					if (tile == "Clock@2")
					{
						Assert.Equal(chinese ? "颜色…" : "Colour...", items[2].Header);
						Assert.Equal(chinese ? "样式" : "Style", items[3].Header);
						var preset = Assert.IsType<MenuItem>(items[3].Items[1]);
						Assert.Equal(chinese ? "大日期" : "Big date", preset.Header);
						preset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
						Assert.Equal("bigdate", style);
					}
					menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
				}
				Assert.Equal(new[] { 1, -1, 1, -1 }, steps);
				if (tile == "Clock@2")
				{
					foreach (var face in new[] { "analog", "world", "date" })
					{
						IslandWindowHost.ClockStyle = face;
						menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
						var labels = menu.Items.OfType<MenuItem>().Select(item => item.Header).ToArray();
						Assert.Equal(face != "world", labels.Contains("Colour..."));
						Assert.Equal(face == "date", labels.Contains("Style"));
						menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
					}
				}
			}
			finally
			{
				IslandWindowHost.ClockStyle = initialStyle;
				window.Close();
			}
		});
	}

	[Fact]
	public void ReminderCountdownAndCallLocationUseDifferentPhrases()
	{
		GlimbarLocalization.SetLanguage("zh-Hans");
		Assert.Equal("10 分钟后提醒", GlimbarLocalization.TranslateFormat("Reminder in {0}", "10 分钟"));
		Assert.Equal("在 Teams 中", GlimbarLocalization.TranslateFormat("In {0}", "Teams"));
		GlimbarLocalization.SetLanguage("en");
		Assert.Equal("Reminder in 10 min", GlimbarLocalization.TranslateFormat("Reminder in {0}", "10 min"));
	}

	[Theory]
	[InlineData("Settings not saved", "设置尚未保存")]
	[InlineData("We'll try again automatically. Click to retry now.", "将自动重试。点击可立即重试。")]
	[InlineData("Couldn't copy this item. Try again.", "未能复制此项，请重试。")]
	[InlineData(IslandWindowHost.ReminderListFullMessage, "提醒列表已满。请先完成一条提醒，再添加新提醒。")]
	public void FailureMessagesFollowTheSelectedLanguage(string key, string translation)
	{
		GlimbarLocalization.SetLanguage("zh-Hans");
		Assert.Equal(translation, GlimbarLocalization.Translate(key));
		GlimbarLocalization.SetLanguage("en");
		Assert.Equal(key, GlimbarLocalization.Translate(key));
	}

	[Theory]
	[InlineData("en", 'A', false, false)]
	[InlineData("zh-Hans", '中', false, false)]
	public void SupportedLanguages_PreserveMetadataAndProvideReadableFontProbe(
		string code, char expectedProbe, bool shaped, bool rightToLeft)
	{
		GlimbarLocalization.SetLanguage(code);

		Assert.Equal(code, GlimbarLocalization.CurrentLanguage.Code);
		Assert.Equal((int)expectedProbe, GlimbarLocalization.FontProbeCodePoint);
		Assert.Equal(shaped, GlimbarLocalization.CurrentLanguage.Shaped);
		Assert.Equal(rightToLeft, GlimbarLocalization.CurrentLanguage.RightToLeft);
	}

	[Theory]
	[InlineData("en-US", "en")]
	[InlineData("fr-FR", "en")]
	[InlineData("zh-CN", "zh-Hans")]
	[InlineData("zh-HK", "zh-Hans")]
	[InlineData("zh-Hant", "zh-Hans")]
	[InlineData("fa-IR", "en")]
	public void SetLanguage_AutoDetectsWindowsCulture(string cultureName, string expectedLanguage)
	{
		CultureInfo originalCulture = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
			GlimbarLocalization.SetLanguage("auto");

			Assert.Equal(expectedLanguage, GlimbarLocalization.CurrentLanguage.Code);
		}
		finally
		{
			CultureInfo.CurrentUICulture = originalCulture;
		}
	}

	[Fact]
	public void SystemLanguageRefreshOnlyAppliesToAutomaticSelection()
	{
		var originalCulture = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
			GlimbarLocalization.SetLanguage("auto");
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-TW");
			Assert.False(GlimbarLocalization.RefreshSystemLanguage("en"));
			Assert.Equal("en", GlimbarLocalization.CurrentLanguage.Code);
			Assert.True(GlimbarLocalization.RefreshSystemLanguage("auto"));
			Assert.Equal("设置", GlimbarLocalization.Translate("Settings"));
			Assert.False(GlimbarLocalization.RefreshSystemLanguage("auto"));

			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
			Assert.False(GlimbarLocalization.RefreshSystemLanguage("zh-Hans"));
			Assert.Equal("zh-Hans", GlimbarLocalization.CurrentLanguage.Code);
			Assert.True(GlimbarLocalization.RefreshSystemLanguage("auto"));
			Assert.Equal("Settings", GlimbarLocalization.Translate("Settings"));
		}
		finally
		{
			CultureInfo.CurrentUICulture = originalCulture;
		}
	}

	[Fact]
	public void SetLanguage_ResolvesCodesWithoutCaseAndFallsBackForUnknownCodes()
	{
		GlimbarLocalization.SetLanguage("ZH-hant");
		Assert.Equal("zh-Hans", GlimbarLocalization.CurrentLanguage.Code);
		Assert.Equal('中', (char)GlimbarLocalization.FontProbeCodePoint);

		GlimbarLocalization.SetLanguage("fr-FR");
		Assert.Equal("en", GlimbarLocalization.CurrentLanguage.Code);
		Assert.Equal("Settings", GlimbarLocalization.Translate("Settings"));
	}

	[Fact]
	public void LanguageOptionsContainOnlyAutomaticEnglishAndSimplifiedChinese()
	{
		Assert.Equal(new[] { "en", "zh-Hans" }, GlimbarLocalization.SupportedLanguages.Select(language => language.Code));
		Assert.Equal(new[] { "auto", "en", "zh-Hans" }, GlimbarLocalization.GetLanguageOptions().Select(option => option.Code));
		Assert.Equal("auto", GlimbarLocalization.NormalizeLanguagePreference(null));
		Assert.Equal("zh-Hans", GlimbarLocalization.NormalizeLanguagePreference("zh-Hant"));
		Assert.Equal("zh-Hans", GlimbarLocalization.NormalizeLanguagePreference("zh-TW"));
		Assert.Equal("en", GlimbarLocalization.NormalizeLanguagePreference("fr"));
	}

	[Fact]
	public void EmbeddedCatalogsCoverEnglishAndSimplifiedChineseOnly()
	{
		var assembly = typeof(GlimbarLocalization).Assembly;
		var resources = assembly.GetManifestResourceNames()
			.Where(name => name.StartsWith("Glimbar.Localization.strings.", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal);
		Assert.Equal(new[] { "Glimbar.Localization.strings.en.json", "Glimbar.Localization.strings.zh-Hans.json" }, resources);

		Dictionary<string, string> ReadCatalog(string code)
		{
			string resourceName = $"Glimbar.Localization.strings.{code}.json";
			using Stream stream = assembly.GetManifestResourceStream(resourceName)
				?? throw new InvalidOperationException($"Embedded translation is missing: {resourceName}.");
			return JsonSerializer.Deserialize(stream, LocalizationDictionaryJsonContext.Default.Translations)
				?? throw new JsonException(resourceName);
		}

		var english = ReadCatalog("en");
		var chinese = ReadCatalog("zh-Hans");
		Assert.NotEmpty(english);
		Assert.Empty(english.Keys.Except(chinese.Keys, StringComparer.Ordinal));
		GlimbarLocalization.SetLanguage("en");
		foreach (var entry in english)
			Assert.Equal(entry.Value, GlimbarLocalization.Translate(entry.Key));
		GlimbarLocalization.SetLanguage("zh-Hans");
		foreach (var entry in chinese)
			Assert.Equal(entry.Value, GlimbarLocalization.Translate(entry.Key));
	}
}
