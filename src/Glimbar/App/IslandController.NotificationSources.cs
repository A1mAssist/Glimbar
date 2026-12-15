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
	private void HandleNotification(NotificationItem notification)
	{
		if (!_settings.MirrorNotifications)
		{
			notification.Icon?.Dispose();
			return;
		}
		_noticeQueue.Enqueue(notification);
		EnqueueHudNotice(notification, null, true);
		ShowHud(HudKind.Notification, GetNotificationDurationSeconds(), "");
	}

	private float GetNotificationDurationSeconds()
	{
		return ColumnCountClamp.ClampNotificationSeconds(_settings.NotificationSeconds);
	}

	private void ShowNotification(string title, string body, Action? onClick = null, float scale = 0f, NoticeGlyph glyph = NoticeGlyph.None)
	{
		NotificationItem notification = new NotificationItem(0u, title, "", title, body, null, glyph, null, "", "");
		_noticeQueue.Enqueue(notification, onClick);
		EnqueueHudNotice(notification, onClick);
		ShowHud(HudKind.Notification, (scale > 0f) ? scale : _islandMetrics.HudSeconds, "");
	}

	private void ShowCaptureSavedNotice(string path, string label, string folder)
	{
		if (_settings.CapturesToShelf)
		{
			AddIncomingShelfFile(path);
		}
		if (folder == "Videos\\Glimbar" && OpenRecordingLauncher(IslandWindow))
		{
			return;
		}
		bool showGlassWarning = folder != "Videos\\Glimbar" && _showCaptureWarning;
		if (showGlassWarning)
		{
			_showCaptureWarning = false;
		}
		Task.Run(async () =>
		{
			string text = await MediaFileClassifier.DescribeMediaFile(path);
			string savedMessage = showGlassWarning ? GetCaptureGlassWarning() : text.Length > 0
				? GlimbarLocalization.TranslateFormat("{0}, in {1}. Click to open.", text, folder)
				: GlimbarLocalization.TranslateFormat("In {0}. Click to open.", folder);
			ShowNotification(GlimbarLocalization.TranslateFormat("{0} saved", GlimbarLocalization.Translate(label)), savedMessage, () =>
			{
				OpenPath(path);
			}, _islandMetrics.HudSeconds + 4f, NoticeGlyph.Camera);
		});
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
