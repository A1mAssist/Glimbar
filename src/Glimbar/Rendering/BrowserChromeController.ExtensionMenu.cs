using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Windowing;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private void HandleExtensionAction(string? message)
	{
		if (message == null) return;
		try
		{
			using var document = JsonDocument.Parse(message);
			var root = document.RootElement;
			string? action = root.GetProperty("act").GetString();
			string? id = root.TryGetProperty("id", out var value) ? value.GetString() : null;
			var view = _extensionViews.FirstOrDefault(item => item.LoadedId == id);
			switch (action)
			{
				case "manage":
					CloseExtensionPopup();
					ExtensionManagerRequested?.Invoke();
					break;
				case "open" when view != null:
					OpenExtension(view, _panelAnchor);
					break;
				case "options" when view != null:
					OpenExtensionOptions(view);
					break;
				case "pin" or "toggle" when view != null:
					var updated = ToggleExtension(_extensions, view.Extension, action == "pin");
					if (updated == null) return;
					_extensions = updated;
					ExtensionsChanged?.Invoke(updated);
					RequestExtensionRestore();
					break;
			}
		}
		catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
		{
			AppLogger.Log("Extensions menu: " + ex.Message);
		}
	}

	internal static BrowserExtension[]? ToggleExtension(IReadOnlyList<BrowserExtension> extensions, BrowserExtension target, bool pin)
	{
		if (pin && !target.Pinned && extensions.Count(item => item.Pinned && item.Enabled) >= MaxPinnedExtensions)
		{
			return null;
		}
		return extensions.Select(item => item.Folder != target.Folder ? item : pin
			? item with { Pinned = !item.Pinned }
			: item with { Enabled = !item.Enabled }).ToArray();
	}

	private string BuildExtensionsPanelHtml()
	{
		const string foreground = "#EFEDE8";
		string background = $"#{_theme.Pill.Red:X2}{_theme.Pill.Green:X2}{_theme.Pill.Blue:X2}";
		var html = new StringBuilder("<!doctype html><meta charset=utf-8><style>");
		html.Append(BuildFontFaceRule("Sora-Regular.ttf", 400));
		html.Append(BuildFontFaceRule("Sora-Medium.ttf", 500));
		html.Append(BuildFontFaceRule("Sora-SemiBold.ttf", 600));
		html.Append($$"""
			*{box-sizing:border-box}html,body{margin:0;background:{{background}};color:{{foreground}}{{WebPlayerResources.ExtensionListStyles}}{{foreground}}}.icon.on{color:{{foreground}}}
			.switch{width:30px;height:18px;border-radius:9px;border:1px solid rgba(239,237,232,.3);position:relative;flex:none;cursor:pointer}
			.switch i{position:absolute;top:2px;left:2px;width:12px;height:12px;border-radius:6px;background:#7d7b76}
			.switch.on{background:{{foreground}};border-color:{{foreground}}}.switch.on i{left:14px;background:{{background}}}
			.foot{border-top:1px solid rgba(239,237,232,.1);height:44px;display:flex;align-items:center;padding:0 14px;color:rgba(239,237,232,.75);cursor:pointer}
			.foot:hover{color:{{foreground}}}
			.empty{padding:10px 14px;color:#b9b6ae}
			</style><div class=head><span>{{MenuLabel("Extensions")}}</span></div>
			""");
		if (_extensionViews.Count == 0)
		{
			html.Append($"<div class=empty>{MenuLabel("Loading…")}</div>");
		}
		foreach (var view in _extensionViews) AppendExtensionRow(html, view);
		html.Append($"<div class=foot onclick=\"send('manage')\">{MenuLabel("Manage extensions…")}</div>");
		html.Append("<script>function send(act,id){chrome.webview.postMessage(JSON.stringify({act:act,id:id||''}))}</script>");
		return html.ToString();
	}

	private static void AppendExtensionRow(StringBuilder html, ExtensionView view)
	{
		string id = WebUtility.HtmlEncode(view.LoadedId);
		string icon = view.IconDataUri.Length == 0 ? "<span class=blank></span>" : $"<img src=\"{view.IconDataUri}\">";
		string title = view.Popup != null ? MenuLabel("Open") : view.Options != null ? MenuLabel("Options") : "";
		var extension = view.Extension;
		html.Append($"<div class=\"row{(extension.Enabled ? "" : " off")}\" title=\"{title}\" onclick=\"send('open','{id}')\">");
		html.Append($"{icon}<span class=name>{WebUtility.HtmlEncode(extension.Name)}</span>");
		if (view.Options != null)
		{
			html.Append($"<button class=icon title=\"{MenuLabel("Options")}\" onclick=\"event.stopPropagation();send('options','{id}')\">{WebPlayerResources.ExtensionOptionsIcon}</button>");
		}
		string pinLabel = MenuLabel(extension.Pinned ? "Unpin from the bar" : "Pin to the bar");
		html.Append($"<button class=\"icon{(extension.Pinned ? " on" : "")}\" title=\"{pinLabel}\" onclick=\"event.stopPropagation();send('pin','{id}')\">{GetPinSvg(extension.Pinned)}</button>");
		string toggleLabel = MenuLabel(extension.Enabled ? "Turn off" : "Turn on");
		html.Append($"<span class=\"switch{(extension.Enabled ? " on" : "")}\" title=\"{toggleLabel}\" onclick=\"event.stopPropagation();send('toggle','{id}')\"><i></i></span></div>");
	}

	private static string BuildFontFaceRule(string fileName, int weight)
	{
		string path = Path.Combine(FontCatalog.FontsDirectory, fileName);
		if (!File.Exists(path)) return "";
		string data = Convert.ToBase64String(File.ReadAllBytes(path));
		return $"@font-face{{font-family:Sora;font-weight:{weight};src:url(data:font/ttf;base64,{data})}}";
	}

	private static string MenuLabel(string label) => WebUtility.HtmlEncode(GlimbarLocalization.Translate(label));

	private static string GetPinSvg(bool pinned)
	{
		string path = pinned
			? "M22.3126 10.1753L20.8984 11.5895L20.1913 10.8824L15.9486 15.125L15.2415 18.6606L13.8273 20.0748L9.58466 15.8321L4.63492 20.7819L3.2207 19.3677L8.17045 14.4179L3.92781 10.1753L5.34202 8.76107L8.87756 8.05396L13.1202 3.81132L12.4131 3.10422L13.8273 1.69L22.3126 10.1753Z"
			: "M13.8273 1.69L22.3126 10.1753L20.8984 11.5895L20.1913 10.8824L15.9486 15.125L15.2415 18.6606L13.8273 20.0748L9.58466 15.8321L4.63492 20.7819L3.2207 19.3677L8.17045 14.4179L3.92781 10.1753L5.34202 8.76107L8.87756 8.05396L13.1202 3.81132L12.4131 3.10422L13.8273 1.69ZM14.5344 5.22554L9.86358 9.89637L7.0417 10.4607L13.5418 16.9609L14.1062 14.139L18.7771 9.46818L14.5344 5.22554Z";
		return "<svg width=15 height=15 viewBox='0 0 24 24' fill='currentColor'><path d='" + path + "'/></svg>";
	}
}
