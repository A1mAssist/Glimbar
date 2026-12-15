using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.App;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class PinnedWebTileCache : IDisposable
{
	private readonly Dictionary<string, SKImage?> _images = new(StringComparer.OrdinalIgnoreCase);

	public IReadOnlyList<WebTile> Tiles { get; private set; } = [];

	public PinnedWebTileCache() => Refresh([], []);

	public void Refresh(IReadOnlyList<WebPin> pins, IReadOnlyCollection<string> hiddenSites)
	{
		var tiles = BrowserChromeController.BuiltInSites
			.Where(site => !hiddenSites.Contains(site.Key))
			.Select(site => new WebTile(site, null, false)).ToList();
		var retained = new HashSet<string>(_images.Comparer);
		foreach (var pin in pins)
		{
			retained.Add(pin.Icon);
			var site = new WebSite("pin:" + pin.Url, pin.Name, pin.Url, pin.Icon);
			tiles.Add(new WebTile(site, GetCachedImage(pin.Icon), true));
		}
		foreach (string path in _images.Keys.Where(path => !retained.Contains(path)).ToArray())
		{
			if (_images.Remove(path, out var image)) image?.Dispose();
		}
		tiles.Add(new WebTile(BrowserChromeController.AddSite, null, false));
		Tiles = tiles.AsReadOnly();
	}

	public int GetIconSize(WebPin pin) => GetCachedImage(pin.Icon) is { } image ? Math.Min(image.Width, image.Height) : 0;

	private SKImage? GetCachedImage(string path)
	{
		if (path.Length == 0) return null;
		if (_images.TryGetValue(path, out var image)) return image;
		try
		{
			if (File.Exists(path)) image = SKImage.FromEncodedData(path);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
		{
			AppLogger.Log($"Pin icon unreadable {path}: {error.Message}");
		}
		return _images[path] = image;
	}

	public void Dispose()
	{
		foreach (var image in _images.Values) image?.Dispose();
		_images.Clear();
		Tiles = [];
	}
}
