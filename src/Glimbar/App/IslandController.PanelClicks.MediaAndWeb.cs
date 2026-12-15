using System.Linq;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleMediaClick(IslandWindow window, IslandHit kind, float x)
	{
		switch (kind)
		{
			case IslandHit.PlayPause:
				window.Renderer.StartPressBounce(kind);
				_mediaSession.TogglePlayPause();
				break;
			case IslandHit.Next:
			case IslandHit.Previous:
				SkipMediaTrack(window, kind);
				break;
			case IslandHit.Progress:
				double position = window.Renderer.GetSeekFraction(x);
				if (position >= 0)
					_mediaSession.SeekToFraction(position);
				break;
			case IslandHit.Lyrics:
				ShowLyricsDrawer();
				break;
			case IslandHit.AlbumBackground:
				ToggleLyricBackgroundStyle();
				break;
			case IslandHit.MusicMute:
				_musicSessionMonitor.ToggleMute();
				ScheduleSettledRedraw();
				break;
			case IslandHit.MusicSource:
				_musicSessionMonitor.ActivateSourceApp();
				break;
		}
	}

	private void SkipMediaTrack(IslandWindow window, IslandHit kind)
	{
		// Animate the pressed button locally and prime every cover before the track can change.
		window.Renderer.StartPressBounce(kind);
		bool next = kind == IslandHit.Next;
		foreach (var island in _islandWindows)
			island.Renderer.BeginTrackTransition(next ? 1 : -1);

		if (next)
			_mediaSession.SkipNext();
		else
			_mediaSession.SkipPrevious();
	}

	private void HandleWebClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.WebTile:
				if (hit.Index < 0 || hit.Index >= _webTiles.Count)
					return;

				window.CloseUntilPointerLeaves();
				_browserChromeController.Toggle(_webTiles[hit.Index].Site, window.GetCompactScreenBounds(), window.Scale);
				break;
			case IslandHit.WebUnpin:
				UnpinWebTile(hit.Index);
				break;
			case IslandHit.WebHide:
				ToggleWebDrawer(window);
				break;
			case IslandHit.WebStop:
				_browserChromeController.Stop();
				break;
		}
	}

	private void UnpinWebTile(int index)
	{
		if (index < 0 || index >= _webTiles.Count || _webTiles[index] is not { Removable: true } tile)
			return;

		string url = tile.Site.Url;
		string key = tile.Site.Key;
		_pendingSettingsUpdates.Enqueue(settings =>
		{
			if (tile.Pinned)
				return settings with { WebPins = settings.WebPins.Where(pin => pin.Url != url).ToArray() };

			var hidden = settings.HiddenWebSites.Where(site => site != key).ToList();
			hidden.Add(key);
			return settings with { HiddenWebSites = hidden.AsReadOnly() };
		});
	}

	private void ToggleWebDrawer(IslandWindow window)
	{
		if (_browserChromeController.IsVisible)
		{
			_browserChromeController.Hide();
			return;
		}

		var tile = _pinnedWebTileCache.Tiles.FirstOrDefault(item => item.Site.Key == _browserChromeController.CurrentSiteKey);
		if (tile is not null)
			_browserChromeController.Show(tile.Site, window.GetCompactScreenBounds(), window.Scale);
	}
}
