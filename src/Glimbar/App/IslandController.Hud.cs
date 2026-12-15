using System;
using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleClipboardCopied()
	{
		PostToMainThread(() =>
		{
			if (_settings.ClipboardCopiedPeek && !_islandWindows.Any((IslandWindow islandWindow) => islandWindow.PanelController.Mode == IslandMode.Expanded))
			{
				ShowHud(HudKind.Copied, 1.2f, GlimbarLocalization.Translate("Copied"));
			}
		});
	}

	private void ShowHud(HudKind kind, float scale, string text = "")
	{
		if (kind is not (HudKind.Volume or HudKind.Brightness))
		{
			scale = SettingValueCoercion.CoerceScale(scale, _settings.LongerNotices);
		}
		Interlocked.Exchange(ref _hudRequest, new HudRequest(kind, scale, text));
		InvalidateIsland();
	}

	private void CommitHudRequest()
	{
		ProcessHudNoticeQueue();
		var request = Interlocked.Exchange(ref _hudRequest, null);
		if (request is null)
			return;

		bool write = _hudLog.Record(request.Kind, Environment.TickCount64, out var summary);
		if (summary != null)
			AppLogger.Log("Pop-ups not each written in ten minutes: " + summary);
		if (write)
			AppLogger.Log($"Pop-up: {request.Kind}");

		_hudKind = request.Kind;
		_hudMessage = request.Message;
		_hudVisibleUntil = _uptimeStopwatch.Elapsed.TotalSeconds + request.Seconds;
		_redraw.Request();
	}

	private void RunAfterDelay(int delayMs, Action action)
	{
		Timer? timer = null;
		timer = new Timer(delegate
		{
			try
			{
				PostToMainThread(() =>
				{
					lock (_hudTimers)
					{
						if (timer != null && _hudTimers.Remove(timer))
						{
							timer.Dispose();
						}
					}
					action();
				});
			}
			catch (Exception exception)
			{
				AppLogger.Log("Timer: " + exception.Message);
			}
		}, null, Timeout.Infinite, Timeout.Infinite);
		lock (_hudTimers)
		{
			_hudTimers.Add(timer);
		}
		timer.Change(delayMs, Timeout.Infinite);
	}
}
