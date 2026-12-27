using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.Notifications;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using ManagedShell.WindowsTray;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	internal readonly record struct ChatTarget(nint Window, uint ProcessId, bool Flashing = false, NotifyIcon? Icon = null);

	internal static void ActivateChat(TaskbarShellHost? host, TaskbarFlashApp app, string? hint, TaskbarFlashSource? source)
	{
		// Only the shell dispatcher can inspect ManagedShell's live tray collection.
		if (host == null) _ = Task.Run(Open);
		else host.PostToShellDispatcher(Open);

		void Open()
		{
			if (host is { _stopped: true } or { _suspended: true }) return;
			try
			{
				var icons = host is null or { NativeTaskbar: true } ? RegisteredChatIcons(app) : host._notificationArea?.TrayIcons;
				var target = FindChatTarget(app, hint, source, host?.ShellState.Windows, icons);
				if (!TryActivateChatTarget(target))
					AppLogger.Log($"Notifications: no unambiguous running {app} window or tray callback");
			}
			catch (Exception error)
			{
				AppLogger.Log($"Notifications: opening the running {app} failed: {error.GetType().Name}");
			}
		}
	}

	internal static bool TryActivateChatTarget(ChatTarget target)
	{
		if (target.Window == 0 || Win32NativeApi.GetWindowThreadProcessId(target.Window, out uint pid) == 0 || pid != target.ProcessId)
			return false;
		if (target.Icon is not { } icon)
		{
			if (!Win32NativeApi.IsWindowVisible(target.Window)) return false;
			TaskbarActivator.ActivateWindow(target.Window);
			return true;
		}
		// Never enter RetryTrayClick: it can fall back to starting the executable.
		if (icon.HWnd != target.Window || !CanActivateChatIcon(icon)) return false;
		var rect = icon.Placement;
		SendTrayClick(icon, MouseButton.Left, new SKRectI(rect.Left, rect.Top, rect.Right, rect.Bottom), singleClick: true);
		return true;
	}

	// Explorer owns the tray when the custom taskbar is off. Never replay a learned
	// callback unless Windows still has that exact HWND/UID and the image still matches.
	private static IEnumerable<NotifyIcon> RegisteredChatIcons(TaskbarFlashApp app)
	{
		foreach (var (key, click) in TrayClickSettings.SettingsByIconKey)
		{
			if (click.Window == 0 || !TrayIconCache.IsUsableClick(click) || !key.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
			int separator = key.LastIndexOf('|');
			if (separator <= 5 || !uint.TryParse(key.AsSpan(separator + 1), out uint uid) ||
				TaskbarFlashApps.Classify(key[5..separator]) != app ||
				Win32NativeApi.GetWindowThreadProcessId(click.Window, out var pid) == 0) continue;
			string image = GameProcessDetector.QueryProcessImagePath((int)pid);
			if (!key.Equals(TaskbarAppKeyParser.BuildTrayIconKey(image, Guid.Empty, uid), StringComparison.OrdinalIgnoreCase)) continue;
			var id = new NotifyIconIdentifier { Size = Marshal.SizeOf<NotifyIconIdentifier>(), Window = click.Window, Uid = uid };
			if (Shell_NotifyIconGetRect(in id, out var bounds) < 0 || bounds.Width <= 0 || bounds.Height <= 0) continue;
			var icon = new NotifyIcon(null!, click.Window) { Path = image, UID = uid, CallbackMessage = click.Message, Version = click.Version };
			SetTrayIconBounds(icon, new SKRectI(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
			yield return icon;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct NotifyIconIdentifier
	{
		internal int Size;
		internal nint Window;
		internal uint Uid;
		internal Guid Guid;
	}

	[DllImport("shell32.dll", ExactSpelling = true)]
	private static extern int Shell_NotifyIconGetRect(in NotifyIconIdentifier id, out NativeRect bounds);

	private static bool CanActivateChatIcon(NotifyIcon icon) =>
		!icon.IsHidden && TrayIconCache.IsUsableClick(new(icon.CallbackMessage, icon.Version));

	internal static ChatTarget FindChatTarget(TaskbarFlashApp app, string? hint, TaskbarFlashSource? source,
		IReadOnlyList<TaskWindow>? windows, IEnumerable<NotifyIcon>? icons)
	{
		string path = HiddenTrayIconResolver.NormalizeExecutablePath(hint);
		bool Matches(nint window, out uint pid, string? iconPath = null)
		{
			if (Win32NativeApi.GetWindowThreadProcessId(window, out pid) == 0 || pid == 0 ||
				(source != null && pid != source.ProcessId)) return false;
			string image = GameProcessDetector.QueryProcessImagePath((int)pid);
			return MatchesChatImage(app, image, path) && (iconPath == null ||
				image.Equals(HiddenTrayIconResolver.NormalizeExecutablePath(iconPath), StringComparison.OrdinalIgnoreCase));
		}

		if (source != null && Matches(source.Window, out uint owner) && Win32NativeApi.IsWindowVisible(source.Window) && IsApplicationWindow(source.Window))
			return new(source.Window, owner);

		var candidates = new List<ChatTarget>();
		void Consider(nint handle, bool flashing)
		{
			if (Win32NativeApi.IsWindowVisible(handle) && Matches(handle, out uint pid) && IsApplicationWindow(handle))
				candidates.Add(new(handle, pid, flashing));
		}
		if (windows == null)
		{
			Win32NativeApi.EnumWindows((window, _) => { Consider(window, false); return true; }, 0);
		}
		else
		{
			foreach (var window in windows) Consider(window.Handle, window.IsFlashing);
		}
		if (icons != null)
		{
			foreach (NotifyIcon icon in icons)
			{
				if (!CanActivateChatIcon(icon) || TaskbarFlashApps.Classify(icon.Path) != app ||
					!Matches(icon.HWnd, out uint pid, icon.Path)) continue;
				candidates.Add(new(icon.HWnd, pid, Icon: icon));
			}
		}
		return SelectChatTarget(candidates);
	}

	internal static bool MatchesChatImage(TaskbarFlashApp app, string image, string expectedPath) =>
		image.Length > 0 && (expectedPath.Length == 0 || image.Equals(expectedPath, StringComparison.OrdinalIgnoreCase)) &&
		TaskbarFlashApps.ProcessNames(app).Contains(Path.GetFileNameWithoutExtension(image), StringComparer.OrdinalIgnoreCase);

	private static bool IsApplicationWindow(nint window) =>
		TaskbarDesktopMinimizer.IsApplicationWindow(Win32NativeApi.GetWindow(window, 4) != 0, Win32NativeApi.GetWindowLongPtr(window, -20)) &&
		(Win32NativeApi.DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0);

	internal static ChatTarget SelectChatTarget(IReadOnlyList<ChatTarget> candidates)
	{
		// A separate login process may be visible while the signed-in client is in the tray.
		var flashing = candidates.Where(candidate => candidate.Flashing).ToArray();
		if (flashing.Length == 1) return flashing[0];
		if (flashing.Length > 1) return default;
		var trays = candidates.Where(candidate => candidate.Icon != null).ToArray();
		if (trays.Length > 1) return default;
		var windows = candidates.Where(candidate => candidate.Icon == null &&
			(trays.Length == 0 || candidate.ProcessId == trays[0].ProcessId)).ToArray();
		if (windows.Length == 1) return windows[0];
		return trays.Length == 1 ? trays[0] : default;
	}
}
