using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	internal static DeckHostServer CreateDeckHost() => new()
	{
		// A null provider would skip validation of the saved Deck pass as well.
		CustomerKeyProvider = static (_, _) => Task.FromException<string?>(
			new DeckKeyUnavailableException("No Deck customer key is available in this build."))
	};

	private void HandleDeckHit(IslandWindow window, IslandHit hit, int index)
	{
		if (!_settings.DeckPanel) return;
		switch (hit)
		{
			case IslandHit.DeckToggle:
				ToggleDeck(window);
				break;
			case IslandHit.DeckAddPhone:
				_deckHost.StartPairing();
				OpenDeckPanel(window);
				break;
			case IslandHit.DeckCancelCode:
				_deckHost.CancelPairing();
				CloseDeckPanel();
				break;
			case IslandHit.DeckAllow:
				_deckHost.RespondToPairingRequest(true);
				break;
			case IslandHit.DeckRefuse:
				_deckHost.RespondToPairingRequest(false);
				break;
			case IslandHit.DeckRemovePhone:
				if (index >= 0 && index < _deckPanelState.Phones.Count)
					_deckHost.RemoveDevice(_deckPanelState.Phones[index].Id);
				break;
			case IslandHit.DeckNetwork:
				OpenPath("ms-settings:network-status");
				break;
		}
		InvalidateIsland();
	}

	private void StopDeck()
	{
		_deckHost.Stop();
		CloseDeckPanel();
		_deckApps = Array.Empty<DeckApp>();
		lock (_installedAppsLock)
			_installedAppChoices = null;
	}

	private void ToggleDeck(IslandWindow window)
	{
		if (_deckHost.DeckState is DeckState.Starting or DeckState.On)
		{
			StopDeck();
			return;
		}

		RefreshDeckApps();
		UpdateDeckStatus();
		OpenDeckPanel(window);
		_deckHost.Start(_deckCommandRouter ??= new DeckCommandRouter(this));
	}

	private void OpenDeckPanel(IslandWindow window)
	{
		if (_deckPanelWindow != window)
			CloseDeckPanel();

		_deckPanelWindow = window;
		window.PanelController.SelectPanel(CardPanel.Deck);
		window.SetHeldOpen(true);
	}

	private void CloseDeckPanel()
	{
		_deckPanelWindow?.ReleaseOpenHold();
		_deckPanelWindow = null;
	}

	private void TickDeckState()
	{
		if (!_settings.DeckPanel && _deckHost.DeckState != DeckState.Off) StopDeck();
		var state = _deckHost.DeckState;
		if (state == DeckState.Off && _deckPanelState.State == DeckState.Off)
			return;

		_deckHost.CheckForAddressChange();
		var next = BuildDeckPanelState(state);
		if (next != _deckPanelState)
		{
			_deckPanelState = next;
			_redraw.Request();
			foreach (var window in _islandWindows)
				window.Renderer.IsDeckActive = state == DeckState.On;
		}

		if (_deckPanelWindow is not null && ShouldReleaseDeckPanel(next))
			CloseDeckPanel();

		if (_deckHost.HasRecentActivity())
			UpdateDeckStatus();
	}

	internal static bool ShouldReleaseDeckPanel(DeckPanelState panel) =>
		panel.State == DeckState.On && panel.Modules.Length == 0 && panel.Pending is null;

	private DeckPanelState BuildDeckPanelState(DeckState deckState)
	{
		var now = DateTimeOffset.UtcNow;
		var phones = BuildDeckPhoneRows(_deckHost.GetPairedDevices(), _deckPanelState.Phones, now);
		var licence = ShouldShowDeckLicence(now, Environment.GetEnvironmentVariable)
			? _deckHost.LicenceFailureState : DeckLicenceState.None;
		return new DeckPanelState(deckState, _deckHost.GetPairingQrModules(), _deckHost.PhoneAwaitingApproval,
			phones, _deckHost.CurrentPairingCode, licence);
	}

	internal static bool ShouldShowDeckLicence(DateTimeOffset now, Func<string, string?> getEnvironmentVariable) =>
		now >= DeckPassTokenCodec.FreeAccessEndsAt ||
		!string.IsNullOrEmpty(getEnvironmentVariable("GLIMBAR_TEST_DECK_LICENCE"));

	internal static IReadOnlyList<DeckPhoneRow> BuildDeckPhoneRows(IReadOnlyList<DeckDevice> devices,
		IReadOnlyList<DeckPhoneRow>? previous, DateTimeOffset now)
	{
		var phones = devices.Select(device => new DeckPhoneRow(device.Id, device.Name,
			device.LastSeen is { } lastSeen && (now - lastSeen).TotalSeconds < 6)).ToArray();
		// The panel compares this list by reference when deciding whether to redraw.
		return previous is not null && previous.SequenceEqual(phones) ? previous : phones;
	}

	private void UpdateDeckStatus()
	{
		var stats = _systemStatsReader.Current;
		var media = _mediaSession.Snapshot;
		var volume = _audioOutputService.VolumeSnapshot;
		bool hasStats = stats.Memory > 0f;
		bool recording = _screenRecorder.IsRecording();
		_deckStatus = new DeckStatus(
			Cpu: hasStats ? Round(stats.Cpu) : null,
			Gpu: Round(stats.Gpu),
			Ram: hasStats ? Round(stats.Memory) : null,
			Temp: Round(stats.GpuTemp ?? stats.CpuTemp),
			Volume: volume.Level,
			Muted: volume.Muted,
			MicMuted: _audioSessionMonitor.MicSnapshot.Muted,
			InputBlocked: SystemActionService.IsForegroundWindowAboveCurrentPrivilege(),
			Media: BuildDeckMedia(media, DateTimeOffset.Now),
			CpuTemp: Round(stats.CpuTemp),
			GpuTemp: Round(stats.GpuTemp),
			Recording: recording,
			RecordingSeconds: recording ? Math.Max(0, _uptimeStopwatch.Elapsed.TotalSeconds - _screenRecorder.StartTimeSeconds) : 0,
			Locked: SystemActionService.IsSessionLocked());

		if (media.ArtworkVersion != _deckArtworkVersion)
		{
			_deckArtworkVersion = media.ArtworkVersion;
			_deckArtworkJpeg = EncodeDeckArtwork(_mediaSession.ArtworkBytes);
		}

		static int? Round(float? value) => value.HasValue ? (int)MathF.Round(value.Value) : null;
	}

	internal static DeckMedia? BuildDeckMedia(MediaSnapshot media, DateTimeOffset now)
	{
		if (!media.HasSession || media.Title.Length == 0)
			return null;

		var timeline = media.Timeline;
		return new DeckMedia(media.Title, media.Artist, media.IsPlaying, timeline.GetProgress(now),
			timeline.Duration.TotalSeconds, media.CanSeek && timeline.HasDuration, media.ArtworkVersion);
	}

	private static byte[]? EncodeDeckArtwork(byte[]? imageBytes)
	{
		if (imageBytes is null)
			return null;

		try
		{
			using var data = SKData.CreateCopy(imageBytes);
			using var codec = SKCodec.Create(data);
			if (codec is null)
				return null;

			using var bitmap = ImageScaler.DecodeScaled(codec, 1024);
			if (bitmap is null)
				return null;

			using var image = SKImage.FromBitmap(bitmap);
			using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 88);
			return jpeg?.ToArray();
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			return null;
		}
	}
}
