using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Threading;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private static string GetTrayAnnouncementPath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "tray-announced");
	}

	private static double GetUnixTimeSeconds()
	{
		return (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
	}

	private static double GetTrayStartDelay()
	{
		lock (TrayAnnouncementLock)
		{
			if (!s_announcementLoaded)
			{
				s_announcementLoaded = true;
				try
				{
					if (File.Exists(GetTrayAnnouncementPath()) && double.TryParse(File.ReadAllText(GetTrayAnnouncementPath()), NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
					{
						s_lastAnnouncementSeconds = result;
					}
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
				{
					AppLogger.Log("Taskbar: " + exception.Message);
				}
			}
			return TrayLookPolicy.GetRemainingCooldownSeconds(GetUnixTimeSeconds(), s_lastAnnouncementSeconds, TaskbarMessageWindow.HasLivelyWindow());
		}
	}

	private static void RecordTrayAnnouncement()
	{
		double announcedAt = GetUnixTimeSeconds();
		lock (TrayAnnouncementLock)
		{
			s_lastAnnouncementSeconds = announcedAt;
			s_announcementLoaded = true;
		}
		try
		{
			File.WriteAllText(GetTrayAnnouncementPath(), announcedAt.ToString("R", CultureInfo.InvariantCulture));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: " + exception.Message);
		}
	}

	private void ScheduleNotificationAreaStart()
	{
		if (_stopped || _notificationArea != null || _trayStartTimer != null)
		{
			return;
		}
		double delaySeconds = GetTrayStartDelay();
		if (delaySeconds <= 0.0)
		{
			StartNotificationArea();
			return;
		}
		AppLogger.Log($"Taskbar: the tray starts in {delaySeconds:0} s, so that apps such as Lively Wallpaper do not take it for Explorer crashing");
		_trayStartTimer = new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromSeconds(delaySeconds)
		};
		_trayStartTimer.Tick += delegate
		{
			_trayStartTimer?.Stop();
			_trayStartTimer = null;
			if (!_stopped && !_suspended)
			{
				StartNotificationArea();
			}
		};
		_trayStartTimer.Start();
	}

	private void StartNotificationArea()
	{
		try
		{
			_trayService = new TrayService();
			_notificationArea = new NotificationArea(Array.Empty<string>(), _trayService, new ExplorerTrayService())
			{
				TrayIcons = new ObservableCollection<NotifyIcon>()
			};
			_appBarManager = new AppBarManager(new ExplorerHelper(_notificationArea));
			_notificationArea.Initialize();
			RecordTrayAnnouncement();
			if (_notificationArea.IsFailed)
			{
				AppLogger.Log("Taskbar: the notification area could not start; tray icons will not show");
			}
			_notificationArea.TrayIcons.CollectionChanged += OnTaskbarCollectionChanged;
			UpdateSubscriptions();
			if (_trayPlacement is { } placement)
			{
				ApplyTrayPlacement(placement.Rect, placement.Edge);
			}
			RefreshShellState();
			StartTrayChecks();
			StartMissingIconRecovery();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: the notification area would not start: " + exception);
		}
	}

	public void SuspendShellIntegration()
	{
		PostToShellDispatcher(() =>
		{
			_suspended = true;
			_refreshTimer?.Stop();
			InvokeTrayServiceCommand("Suspend");
			if (_notificationArea != null)
			{
				AppLogger.Log($"Taskbar: tray paused; {TaskbarMessageWindow.NotifyTaskbarWindows(GetTrayWindowHandles())} apps told to show their icons in Windows' tray");
			}
		});
	}

	public void ResumeShellIntegration()
	{
		PostToShellDispatcher(() =>
		{
			if (!_stopped)
			{
				_suspended = false;
				_refreshTimer?.Start();
				if (_notificationArea == null)
				{
					ScheduleNotificationAreaStart();
				}
				else
				{
					InvokeTrayServiceCommand("Resume");
					AppLogger.Log($"Taskbar: tray back; {TaskbarMessageWindow.BroadcastTaskbarCreated()} windows told");
					StartMissingIconRecovery();
				}
				RefreshShellState();
			}
		});
	}

	private IEnumerable<nint> GetTrayWindowHandles()
	{
		return _notificationArea?.TrayIcons.Select((NotifyIcon notifyIcon) => notifyIcon.HWnd).ToArray() ?? Array.Empty<nint>();
	}

	private void InvokeTrayServiceCommand(string command)
	{
		if (_trayService == null)
		{
			return;
		}
		try
		{
			typeof(TrayService).GetMethod(command, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_trayService, null);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: tray " + command + ": " + exception.Message);
		}
	}

	public void SetTrayPlacement(SKRectI bounds, IslandSide side)
	{
		PostToShellDispatcher(() =>
		{
			_trayPlacement = (bounds, side);
			ApplyTrayPlacement(bounds, side);
		});
	}

	private void ApplyTrayPlacement(SKRectI bounds, IslandSide side)
	{
		_notificationArea?.SetTrayHostSizeData(new TrayHostSizeData
		{
			edge = side switch
			{
				IslandSide.Left => NativeMethods.ABEdge.ABE_LEFT,
				IslandSide.Right => NativeMethods.ABEdge.ABE_RIGHT,
				_ => NativeMethods.ABEdge.ABE_BOTTOM,
			},
			rc = new NativeMethods.Rect
			{
				Left = bounds.Left,
				Top = bounds.Top,
				Right = bounds.Right,
				Bottom = bounds.Bottom
			}
		});
	}

	private void ReleaseNotificationArea(NotificationArea area)
	{
		InvokeTrayServiceCommand("Suspend");
		int notifiedCount = TaskbarMessageWindow.NotifyTaskbarWindows(GetTrayWindowHandles());
		try
		{
			FieldInfo? serviceField = typeof(NotificationArea).GetField("shellServiceObject", BindingFlags.Instance | BindingFlags.NonPublic);
			MethodInfo? destroyWindows = typeof(TrayService).GetMethod("DestroyWindows", BindingFlags.Instance | BindingFlags.NonPublic);
			if (serviceField != null && destroyWindows != null && _trayService != null)
			{
				(serviceField.GetValue(area) as IDisposable)?.Dispose();
				destroyWindows.Invoke(_trayService, null);
				AppLogger.Log($"Taskbar: tray let go; {notifiedCount} apps told to show their icons in Windows' tray");
				return;
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: letting the tray go quietly: " + exception.Message);
		}
		area.Dispose();
		RecordTrayAnnouncement();
	}
}
