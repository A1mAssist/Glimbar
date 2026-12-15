using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const int SiteLabelLength = 24;
	private long _pinFeedbackAt;

	private void NavigateBack()
	{
		if (ActivePage is { CanGoBack: true } page)
		{
			page.GoBack();
		}
		else
		{
			HidePopupPage();
		}
	}

	private void NavigateAddress()
	{
		string url = ResolveAddress(_address);
		if (ActivePage is { } page && url.Length != 0)
		{
			page.Navigate(url);
			_editingAddress = false;
			FocusWebView();
			RenderChromeFrame();
		}
	}

	internal static string ResolveAddress(string input)
	{
		string text = input.Trim();
		if (text.Length == 0 || text.Contains("://")) return text;
		return text.Contains('.') && !text.Contains(' ')
			? "https://" + text
			: "https://www.google.com/search?q=" + Uri.EscapeDataString(text);
	}

	internal static string GetSiteLabel(string source, string? title)
	{
		if (string.IsNullOrWhiteSpace(title)) title = new Uri(source).Host;
		int separator = title.LastIndexOf(" - ", StringComparison.Ordinal);
		if (separator > 0 && title.Length - separator < SiteLabelLength)
		{
			title = title[(separator + 3)..];
		}
		return title.Length > SiteLabelLength ? title[..SiteLabelLength].TrimEnd() : title;
	}

	private async Task PinCurrentSiteAsync()
	{
		var page = ActivePage;
		var session = _session;
		if (page == null || session == null) return;
		try
		{
			string source = page.Source;
			string name = GetSiteLabel(source, page.DocumentTitle);
			string iconPath = await SaveFaviconAsync(page, source);
			if (session.IsClosed) return;
			SitePinRequested?.Invoke(name, source, iconPath);
			long pinnedAt = _pinFeedbackAt = Environment.TickCount64;
			RenderChromeFrame();
			await Task.Delay(1500);
			if (!session.IsClosed && _pinFeedbackAt == pinnedAt)
			{
				_pinFeedbackAt = 0;
				RenderChromeFrame();
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Pin: " + ex.Message);
		}
	}

	private static async Task<string> SaveFaviconAsync(CoreWebView2 page, string source)
	{
		try
		{
			using Stream stream = await page.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
			if (stream == null || stream.Length == 0) return "";
			string folder = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "webicons");
			Directory.CreateDirectory(folder);
			string path = Path.Combine(folder, $"{new Uri(source).Host}-{DateTime.Now:yyyyMMddHHmmss}.png");
			using FileStream destination = File.Create(path);
			await stream.CopyToAsync(destination);
			return path;
		}
		catch (Exception ex)
		{
			AppLogger.Log("Favicon unavailable: " + ex.Message);
			return "";
		}
	}
}
