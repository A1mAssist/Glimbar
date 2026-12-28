using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private Action<bool>? _followWeather;
		private Action? _refreshWidgetToggles;

		private void BuildOnlineWidgets()
		{
			var panel = GetOrCreatePanel("Online widgets");
			panel.Children.Add(CreateSectionHeading("Prices"));
			panel.Children.Add(BuildSettingsSection(
				BuildTickerRow(Labels.Prices,
					Current.TickerSymbols, symbols => Update(current => current with { TickerSymbols = symbols }))));

			panel.Children.Add(CreateSectionHeading("Currencies"));
			panel.Children.Add(BuildSettingsSection(
				BuildIslandWidgetToggle(Labels.CurrencyTile, WidgetTiles.Currency),
				BuildTextFieldRow(Labels.Currencies,
					Current.CurrencyWatch, value => Update(current => current with { CurrencyWatch = value }), normalize: FormatCurrencies)));
			panel.Children.Add(CreateSectionHeading("Website checks"));
			panel.Children.Add(BuildSettingsSection(
				BuildIslandWidgetToggle(Labels.WebsiteTile, WidgetTiles.Website),
				BuildTextFieldRow(Labels.SitesToWatch,
					Current.SitesWatch, value => Update(current => current with { SitesWatch = value }), 260, normalize: FormatSites)));
			panel.Children.Add(CreateSectionHeading("Ping"));
			panel.Children.Add(BuildSettingsSection(
				BuildIslandWidgetToggle(Labels.PingTile, WidgetTiles.Ping),
				BuildTextFieldRow(Labels.Ping,
					Current.PingHost, host => Update(current => current with { PingHost = host }), 180,
					normalize: host => host.Length == 0 ? "1.1.1.1" : host)));
		}

		private Grid BuildIslandWidgetToggle(SettingText label, WidgetTiles tile)
		{
			var feedback = CreateTextBlock("", _accentTextBrush, 12);
			feedback.Visibility = Visibility.Collapsed;
			var toggle = new ToggleSwitch(Latest.GetSelectedWidgets().Contains(tile), _themeService.ToggleTheme) { VerticalAlignment = VerticalAlignment.Center };
			_refreshWidgetToggles += () =>
			{
				toggle.SetChecked(Latest.GetSelectedWidgets().Contains(tile), true);
				feedback.Visibility = Visibility.Collapsed;
			};
			toggle.Toggled += enabled =>
			{
				var selected = Latest.GetSelectedWidgets();
				if (selected.Contains(tile) == enabled) return;
				if (enabled && selected.Count >= WidgetListNormalizer.MaxTiles)
				{
					toggle.SetChecked(false, true);
					feedback.Text = GlimbarLocalization.TranslateFormat("Maximum {0} widgets allowed in the island. Unselect one first to add it.", WidgetListNormalizer.MaxTiles);
					feedback.Visibility = Visibility.Visible;
					return;
				}
				Update(current =>
				{
					var tiles = current.GetSelectedWidgets();
					return tiles.Contains(tile) == enabled ? current : current with
					{
						ChosenWidgets = WidgetListNormalizer.Format(WidgetListNormalizer.Toggle(tiles, tile))
					};
				});
				_refreshWidgetToggles?.Invoke();
				_widgetPreviewRefreshAction?.Invoke();
			};
			return BuildSettingRow(label, toggle, feedback: feedback);
		}

		private static string FormatCurrencies(string text)
		{
			var (baseCurrency, targets) = TextLinkParser.ParsePair(text);
			return TextLinkParser.FormatPair(baseCurrency, targets);
		}

		private static string? FormatSites(string text)
		{
			var links = TextLinkParser.FindLinks(text);
			if (text.Length > 0 && links.Count == 0) return null;
			return string.Join(", ", links.Select(uri =>
				uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.PathAndQuery == "/" && uri.Fragment.Length == 0
					? uri.Host
					: uri.AbsoluteUri));
		}

		private void BuildHardwareSettings()
		{
			bool fahrenheit = Current.StatsFahrenheit ?? Current.WeatherFahrenheit;
			var network = BuildOptionRow(Labels.NetworkSpeed,
				[("NetworkBytes", "MB/s"), ("NetworkBits", "Mbps")], Current.NetworkInBits ? "NetworkBits" : "NetworkBytes",
				choice => Update(current => current with { NetworkInBits = choice == "NetworkBits" }));
			bool followingWeather = false;
			var hardware = BuildOptionRow(Labels.Temperature,
				[("TempCelsius", "°C"), ("TempFahrenheit", "°F")], fahrenheit ? "TempFahrenheit" : "TempCelsius",
				choice =>
				{
					if (!followingWeather) Update(current => current with { StatsFahrenheit = choice == "TempFahrenheit" });
				});
			_followWeather = enabled =>
			{
				followingWeather = true;
				try { SelectToggleByTag(hardware, enabled ? "TempFahrenheit" : "TempCelsius"); }
				finally { followingWeather = false; }
			};
			var panel = GetOrCreatePanel("Gaming");
			panel.Children.Add(CreateSectionHeading("Hardware monitoring"));
			panel.Children.Add(BuildSettingsSection(BuildIslandWidgetToggle(Labels.StatsTile, WidgetTiles.Stats), network, hardware,
				BuildCpuTemperatureRow()));
		}
}
