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
			case IslandHit.MusicMute:
				_audioOutputService.QueueMuteToggle();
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
}
