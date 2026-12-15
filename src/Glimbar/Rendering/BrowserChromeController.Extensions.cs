using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const int MaxPinnedExtensions = 3;
	private IReadOnlyList<BrowserExtension> _extensions = [];
	private IReadOnlyList<ExtensionView> _extensionViews = [];
	private ExtensionView[] _pinnedExtensions = [];
	private static string ExtensionsIndexPath => Path.Combine(ChromeExtensionInstaller.GetExtensionsDirectory(), "loaded.json");

	public void SetExtensions(IReadOnlyList<BrowserExtension> extensions)
	{
		_extensions = extensions;
		UiDispatcher.Post(RequestExtensionRestore);
	}

	private void RequestExtensionRestore()
	{
		if (_session is { } session && _mainPage is { } page)
		{
			_ = session.RestoreExtensionsAsync(() => SyncExtensionsAsync(session, page, _extensions));
		}
	}

	private async Task SyncExtensionsAsync(WebViewSession session, CoreWebView2 page, IReadOnlyList<BrowserExtension> extensions)
	{
		try
		{
			var index = LoadExtensionsIndex();
			if (extensions.Count == 0 && index.Count == 0)
			{
				if (_extensionViews.Count != 0) RefreshExtensionViews(extensions, index);
				return;
			}
			IReadOnlyList<CoreWebView2BrowserExtension> installed;
			try
			{
				installed = await page.Profile.GetBrowserExtensionsAsync();
			}
			catch (COMException ex)
			{
				AppLogger.Log($"Extensions: list unavailable (0x{ex.HResult:X8}); adding what is missing");
				installed = [];
			}
			if (session.IsClosed) return;
			var byId = installed.ToDictionary(extension => extension.Id);
			var requestedIds = extensions.Select(extension => index.GetValueOrDefault(extension.Folder)).ToHashSet();
			var managedIds = index.Values.ToHashSet();
			foreach (var item in installed)
			{
				if (managedIds.Contains(item.Id) && !requestedIds.Contains(item.Id))
				{
					await item.RemoveAsync();
					if (session.IsClosed) return;
				}
			}
			foreach (var extension in extensions)
			{
				var change = ChromeExtensionInstaller.EnsureExtensionShim(extension.Folder);
				CoreWebView2BrowserExtension? loaded = null;
				if (index.TryGetValue(extension.Folder, out string? id) && byId.TryGetValue(id, out loaded))
				{
					if (change == ShimChange.Manifest)
					{
						byId.Remove(id);
						await loaded.RemoveAsync();
						if (session.IsClosed) return;
						loaded = null;
					}
					else if (change != ShimChange.None && loaded.IsEnabled)
					{
						await loaded.EnableAsync(false);
						if (session.IsClosed) return;
						await loaded.EnableAsync(true);
						if (session.IsClosed) return;
					}
				}
				if (loaded == null)
				{
					if (!Directory.Exists(extension.Folder))
					{
						AppLogger.Log($"Extension {extension.Name}: its folder is gone");
						continue;
					}
					try
					{
						loaded = await page.Profile.AddBrowserExtensionAsync(extension.Folder);
					}
					catch (COMException ex)
					{
						if (session.IsClosed) return;
						AppLogger.Log($"Extension {extension.Name} would not load (0x{ex.HResult:X8}) from {extension.Folder}");
						continue;
					}
					if (session.IsClosed) return;
					index[extension.Folder] = loaded.Id;
					SaveExtensionsIndex(index);
					AppLogger.Log("Extension loaded: " + loaded.Name);
				}
				if (loaded.IsEnabled != extension.Enabled)
				{
					await loaded.EnableAsync(extension.Enabled);
					if (session.IsClosed) return;
				}
			}
			var folders = extensions.Select(extension => extension.Folder).ToHashSet();
			foreach (string folder in index.Keys.Where(folder => !folders.Contains(folder)).ToArray())
			{
				index.Remove(folder);
			}
			SaveExtensionsIndex(index);
			RefreshExtensionViews(extensions, index);
		}
		catch (Exception ex)
		{
			if (!session.IsClosed)
			{
				AppLogger.Log($"Extensions: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message} (WebView2 {CoreWebView2Environment.GetAvailableBrowserVersionString()})");
			}
		}
	}

	private static Dictionary<string, string> LoadExtensionsIndex()
	{
		try
		{
			string path = ExtensionsIndexPath;
			return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [] : [];
		}
		catch (Exception ex) when (ex is IOException or JsonException)
		{
			return [];
		}
	}

	private static void SaveExtensionsIndex(Dictionary<string, string> index)
	{
		try
		{
			Directory.CreateDirectory(ChromeExtensionInstaller.GetExtensionsDirectory());
			File.WriteAllText(ExtensionsIndexPath, JsonSerializer.Serialize(index));
		}
		catch (IOException ex)
		{
			AppLogger.Log("Extensions index: " + ex.Message);
		}
	}

	private void ClearExtensionViews()
	{
		foreach (var view in _extensionViews) view.Icon?.Dispose();
		_extensionViews = [];
		_pinnedExtensions = [];
	}

	private void RefreshExtensionViews(IReadOnlyList<BrowserExtension> extensions, Dictionary<string, string> index)
	{
		ClearExtensionViews();
		var views = new List<ExtensionView>();
		foreach (var extension in extensions)
		{
			if (!index.TryGetValue(extension.Folder, out string? loadedId)) continue;
			try
			{
				string manifest = File.ReadAllText(Path.Combine(extension.Folder, "manifest.json"));
				string? fileName = ExtensionManifestReader.ReadIconPath(manifest, 32);
				SKImage? icon = null;
				string iconDataUri = "";
				if (fileName != null && File.Exists(Path.Combine(extension.Folder, fileName)))
				{
					byte[] bytes = File.ReadAllBytes(Path.Combine(extension.Folder, fileName));
					icon = SKImage.FromEncodedData(bytes);
					string mimeType = fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? "image/svg+xml" : "image/png";
					iconDataUri = $"data:{mimeType};base64,{Convert.ToBase64String(bytes)}";
				}
				views.Add(new ExtensionView(extension, loadedId, ExtensionManifestReader.ReadPopupPath(manifest),
					ExtensionManifestReader.ReadOptionsPagePath(manifest), icon, iconDataUri));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				AppLogger.Log($"Extension {extension.Name}: {ex.Message}");
			}
		}
		_extensionViews = views;
		_pinnedExtensions = views.Where(view => view.Extension.Pinned && view.Extension.Enabled).Take(MaxPinnedExtensions).ToArray();
		if (_panelOpen && _popupExtensionId == null)
		{
			_ = ShowExtensionPanelAsync();
		}
		RenderChromeFrame();
	}
}
