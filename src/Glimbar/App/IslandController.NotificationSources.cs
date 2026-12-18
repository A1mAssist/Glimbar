using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void ShowNotification(string title, string body, Action? onClick = null, float scale = 0f, NoticeGlyph glyph = NoticeGlyph.None)
	{
		NotificationItem notification = new NotificationItem(0u, title, "", title, body, null, glyph, null, "", "");
		_noticeQueue.Enqueue(notification, onClick);
		EnqueueHudNotice(notification, onClick);
		ShowHud(HudKind.Notification, (scale > 0f) ? scale : _islandMetrics.HudSeconds, "");
	}

	private static void OpenPath(string path)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Could not open " + path + ": " + exception.Message);
		}
	}

	private void HandleNotifyRequest(NotifyRequest request)
	{
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Script"), "", request.Title, request.Body, null, NoticeGlyph.Script, null, "", "");
		_noticeQueue.Enqueue(notification);
		EnqueueHudNotice(notification, null);
		ShowHud(HudKind.Notification, request.Seconds, "");
	}
}
