using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Notifications;

internal sealed class NotificationMute
{
	internal enum Choice { QuarterHour = 15, Hour = 60, UntilExit, Resume }
	internal readonly record struct App(int Pid, DateTime Started, string Name);
	private Process? _process;
	private int _mutedPid;
	private double _until;
	private Choice _duration;

	internal bool Active(double now) => Volatile.Read(ref _process) != null || now < Volatile.Read(ref _until);

	// Capture before the menu takes focus; a reused PID must not mute for a different app.
	internal static App? CaptureApp(nint window)
	{
		if (window == 0 || Win32NativeApi.GetWindowThreadProcessId(window, out uint pid) == 0 || pid == Environment.ProcessId)
			return null;
		try
		{
			using var process = Process.GetProcessById((int)pid);
			return new(process.Id, process.StartTime, process.ProcessName);
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
	}

	internal List<TrayMenuItem> Menu(double now, App? app)
	{
		var items = new List<TrayMenuItem>();
		if (Active(now))
		{
			items.Add(new((int)Choice.Resume, GlimbarLocalization.Translate("Resume island notifications")));
			items.Add(TrayMenuItem.Separator);
		}
		items.Add(new((int)Choice.QuarterHour, GlimbarLocalization.Translate("Mute for 15 minutes"),
			now < _until && _duration == Choice.QuarterHour));
		items.Add(new((int)Choice.Hour, GlimbarLocalization.Translate("Mute for 1 hour"), now < _until && _duration == Choice.Hour));
		items.Add(new((int)Choice.UntilExit, app is { } target ? GlimbarLocalization.TranslateFormat("Mute until {0} exits", target.Name)
			: GlimbarLocalization.Translate("Mute until the current app exits"), _process != null && app?.Pid == _mutedPid, enabled: app != null));
		return items;
	}

	internal void Select(Choice choice, double now, App? app)
	{
		if (choice == Choice.UntilExit && app is { } target)
		{
			Process? process = null;
			try
			{
				process = Process.GetProcessById(target.Pid);
				if (process.StartTime != target.Started) return;
				Clear();
				_mutedPid = target.Pid;
				_process = process;
				process.Exited += OnExited;
				process.EnableRaisingEvents = true;
				process = null; // Owned until exit or replacement.
			}
			catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
			{
				Interlocked.CompareExchange(ref _process, null, process);
				AppLogger.Log("Notifications: could not watch the current app: " + ex.GetType().Name);
			}
			finally { process?.Dispose(); }
			return;
		}
		Clear();
		if (choice is Choice.QuarterHour or Choice.Hour)
		{
			_duration = choice;
			Volatile.Write(ref _until, now + (int)choice * 60);
		}
	}

	private void OnExited(object? sender, EventArgs args)
	{
		if (sender is Process process && Interlocked.CompareExchange(ref _process, null, process) == process)
			process.Dispose();
	}

	internal void Clear()
	{
		Volatile.Write(ref _until, 0);
		Interlocked.Exchange(ref _process, null)?.Dispose();
	}
}
