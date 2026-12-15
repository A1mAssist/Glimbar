using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed class DeckCommandRouter(IslandController controller) : IDeckSurfaceHost
	{
		private readonly IslandController _controller = controller;

		public DeckWake? HostWakeInfo => _controller._deckHost.WakeInfo;
		public string HostName => Environment.MachineName;
		public string Theme => DeckSurfaceTheme.ResolveTheme(_controller._settings.Surface);

		public string AccentColor
		{
			get
			{
				var settings = _controller._settings;
				SKColor accent = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom).Accent;
				return $"#{accent.Red:X2}{accent.Green:X2}{accent.Blue:X2}";
			}
		}

		public IReadOnlyList<DeckAction> DeckActions
		{
			get
			{
				// A slow or failed shell refresh must leave the last snapshot available.
				Task.WaitAny([_controller._deckRefreshTask], DeckRefreshTimeoutMs);
				return _controller._deckApps.Select(app => app.Action).ToList().AsReadOnly();
			}
		}

		public DeckStatus GetDeckStatus() => _controller._deckStatus;
		public byte[]? GetMediaArtwork() => _controller._deckArtworkJpeg;

		public void ExecuteCommand(string actionId)
		{
			if (actionId == DeckActionKeyMap.MovieFull)
			{
				FramedWindowTracker.ToggleForegroundFullscreen();
				return;
			}

			if (TryControlMediaSession(actionId))
				return;

			if (DeckActionKeyMap.TryGetKeys(actionId) is { } keys)
			{
				SystemActionService.ThrowIfForegroundWindowRequiresElevation();
				KeyboardInputSender.TrySendChord(keys.ToArray());
				return;
			}

			if (ResolveSystemCommand(actionId) is { } command)
			{
				command();
				return;
			}

			switch (actionId)
			{
				case DeckActionKeyMap.GameShot:
					_controller.PostToMainThread(_controller.TakeScreenshot);
					break;
				case DeckActionKeyMap.WorkSnip:
					_controller.PostToMainThread(() => _controller.ScheduleCapture(CaptureKind.Snip));
					break;
				case DeckActionKeyMap.GameRecord:
					_controller.PostToMainThread(_controller.ToggleScreenRecording);
					break;
				case DeckActionKeyMap.PcMic:
					_controller._audioSessionMonitor.RequestMuteToggle("from PC Deck");
					break;
				default:
					if (FindApp(actionId) is { } app)
						PinnedAppLauncher.TryLaunch(new LaunchSlot(app.Path, app.Action.Label, null));
					break;
			}
		}

		internal static Action? ResolveSystemCommand(string actionId) => actionId switch
		{
			DeckActionKeyMap.PcDesktop => SystemActionService.ShowDesktop,
			DeckActionKeyMap.SystemLock => SystemActionService.LockComputer,
			DeckActionKeyMap.SystemSleep => SystemActionService.SleepComputer,
			DeckActionKeyMap.SystemRestart => SystemActionService.ScheduleRestart,
			DeckActionKeyMap.SystemShutdown => SystemActionService.ScheduleShutdown,
			_ => null
		};

		private bool TryControlMediaSession(string actionId)
		{
			var session = _controller._mediaSession;
			switch (ResolveMediaAction(actionId, session.Snapshot, FramedWindowTracker.GetForegroundProcessName))
			{
				case DeckActionKeyMap.MediaNext:
					session.SkipNext();
					return true;
				case DeckActionKeyMap.MediaPrevious:
					session.SkipPrevious();
					return true;
				case DeckActionKeyMap.MediaPlayPause:
					session.TogglePlayPause();
					return true;
				default:
					return false;
			}
		}

		// A missing session action leaves the original key binding in effect, including Space for movie playback.
		internal static string? ResolveMediaAction(string actionId, MediaSnapshot media, Func<string> foregroundProcess) =>
			actionId switch
			{
				DeckActionKeyMap.MoviePlay when DeckActionAppKeys.ShouldLaunchWithKeys(
					foregroundProcess(), media.HasSession, media.AppId) => DeckActionKeyMap.MediaPlayPause,
				DeckActionKeyMap.MediaPlayPause or DeckActionKeyMap.MediaNext or DeckActionKeyMap.MediaPrevious
					when DeckActionAppKeys.IsLaunchableApp(foregroundProcess(), media.HasSession) => actionId,
				_ => null
			};

		public void MoveMouseBy(int dx, int dy) => SystemActionService.MoveMouseBy(dx, dy);
		public void ClickMouseButton(string button) => SystemActionService.ClickMouseButton(button);
		public void PressMouseButton(string button) => SystemActionService.PressMouseButton(button);
		public void ReleaseMouseButton(string button) => SystemActionService.ReleaseMouseButton(button);
		public void ScrollMouseWheel(int amount) => SystemActionService.ScrollMouseWheel(amount);
		public void ScrollMouseHorizontal(int amount) => SystemActionService.ScrollMouseHorizontal(amount);
		public void ZoomMouseWheel(int amount) => SystemActionService.ZoomMouseWheel(amount);
		public void TypeText(string text) => SystemActionService.TypeText(text);
		public void PressKey(string key, int times) => SystemActionService.PressKey(key, times);

		public void SetOutputVolume(double level) =>
			_controller.PostToMainThread(() => _controller._audioOutputService.QueueVolumeChange((float)level));

		public void SeekPlayback(double positionFraction) =>
			_controller.PostToMainThread(() => _controller._mediaSession.SeekToFraction(positionFraction));

		public void SetPhoneBattery(int percent, bool charging, string phoneName)
		{
			_controller._deckPhoneReading = new DeckPhoneReading(phoneName.Length > 0 ? phoneName : "Phone",
				percent, charging, DateTime.UtcNow);
			_controller.InvalidateIsland();
		}

		private DeckApp? FindApp(string actionId) =>
			_controller._deckApps.FirstOrDefault(app => app.Action.Id == actionId);

		private string? FindChoicePath(string choiceId) =>
			_controller.GetInstalledAppChoices().FirstOrDefault(item => item.Choice.Id == choiceId).Path;

		public byte[]? GetAppIcon(string actionId) => FindApp(actionId)?.Icon;

		public IReadOnlyList<DeckAppChoice> GetAvailableAppChoices() =>
			AvailableDeckAppChoices(_controller._deckApps, _controller.GetInstalledAppChoices());

		public byte[]? GetChoiceIcon(string choiceId)
		{
			if (FindChoicePath(choiceId) is not { } path)
				return null;

			return RunDeckShellTask(() => RenderAppIconPng(path)).GetAwaiter().GetResult();
		}

		public void PinApp(string choiceId)
		{
			if (FindChoicePath(choiceId) is { } path)
				_controller.SetDeckAppPinned(path, pinned: true);
		}

		public void UnpinApp(string actionId)
		{
			if (FindApp(actionId) is { } app)
				_controller.SetDeckAppPinned(app.Path, pinned: false);
		}
	}
}
