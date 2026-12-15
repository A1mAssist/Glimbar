using Glimbar.Rendering;
using Glimbar.Core.UiSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void SubscribeBrowserEvents()
	{
		_browserChromeController.StateChanged += InvalidateIsland;
		_browserChromeController.ExtensionsChanged += extensions =>
		{
			_pendingSettingsUpdates.Enqueue(settings => settings with { WebExtensions = extensions });
			InvalidateIsland();
		};
		_browserChromeController.ExtensionManagerRequested += () => OpenSettingsSection("Web workspace", "Browser extensions");
		_browserChromeController.IsKnownUrl = url => BrowserUrlMatcher.IsKnownUrl(url,
			_settings.WebPins.Select(pin => pin.Url),
			BrowserChromeController.BuiltInSites.Where(site => !_settings.HiddenWebSites.Contains(site.Key)).Select(site => site.Url));
		_browserChromeController.SitePinRequested += (name, url, key) =>
		{
			_pendingSettingsUpdates.Enqueue(settings => PinWebSite(settings, new WebPin(name, url, key)));
			InvalidateIsland();
		};
	}

	internal static AppSettings PinWebSite(AppSettings settings, WebPin pin)
	{
		string? builtIn = BrowserUrlMatcher.FindBuiltInKey(pin.Url,
			BrowserChromeController.BuiltInSites.Select(site => (site.Key, site.Url)));
		if (builtIn != null && settings.HiddenWebSites.Contains(builtIn))
			return settings with { HiddenWebSites = settings.HiddenWebSites.Where(key => key != builtIn).ToArray() };

		var pins = settings.WebPins.Where(existing => existing.Url != pin.Url).ToList();
		pins.Add(pin);
		return settings with { WebPins = pins.AsReadOnly() };
	}

	private void FetchWebPinIcons(IReadOnlyList<WebPin> pins)
	{
		foreach (var pin in pins)
		{
			int size = _pinnedWebTileCache.GetIconSize(pin);
			if (size >= SiteLogoCache.MinimumSize || !_requestedWebIcons.Add(pin.Url)) continue;
			_ = Task.Run(async () =>
			{
				var icon = await SiteLogoCache.FetchLargerIconAsync(pin.Url, size);
				if (icon != null) PostToMainThread(() => UpdateWebPinIcon(pin, icon));
			});
		}
	}

	private void UpdateWebPinIcon(WebPin pin, string icon)
	{
		_pendingSettingsUpdates.Enqueue(settings => settings with
		{
			WebPins = settings.WebPins.Select(item => item.Url == pin.Url ? item with { Icon = icon } : item).ToList().AsReadOnly()
		});
		InvalidateIsland();

		if (pin.Icon.Length == 0 || string.Equals(icon, pin.Icon, StringComparison.OrdinalIgnoreCase)) return;
		try
		{
			string cache = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SiteLogoCache.GetCacheDirectory()));
			string oldIcon = Path.GetFullPath(pin.Icon);
			if (string.Equals(cache, Path.GetDirectoryName(oldIcon), StringComparison.OrdinalIgnoreCase) &&
				!string.Equals(oldIcon, Path.GetFullPath(icon), StringComparison.OrdinalIgnoreCase))
				File.Delete(oldIcon);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			AppLogger.Log("Old site icon kept: " + ex.Message);
		}
	}
}
