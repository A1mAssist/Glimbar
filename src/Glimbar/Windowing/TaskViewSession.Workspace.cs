using System;
using System.Linq;
using System.Windows;
using Glimbar.App;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal readonly record struct TaskViewDrop(TaskViewWindow Target, Guid? Desktop, TaskViewZone? Zone);

internal sealed partial class TaskViewSession
{
	private TaskViewPlacement[] _workspace = settings.WindowWorkspace;
	private TaskViewWindow? _dropScreen;
	private bool _placementPending;
	internal bool HasWorkspace => _workspace.Length != 0;

	internal void UpdateWorkspace(TaskViewPlacement[] workspace)
	{
		if (_disposed || ReferenceEquals(_workspace, workspace)) return;
		_workspace = workspace;
		foreach (var screen in _screens) screen.RefreshWorkspace();
	}

	private void Report(string text)
	{
		foreach (var screen in _screens) screen.Report(text);
	}

	internal void SaveWorkspace()
	{
		if (_disposed || queueSettingsEdit == null) return;
		var windows = TaskViewSource.Collect(_desktops);
		var saved = windows.Select(TaskViewWorkspace.Capture).OfType<TaskViewPlacement>().ToArray();
		if (saved.Length == 0) { Report(Translate("No windows to save. The previous workspace is unchanged.")); return; }
		UpdateWorkspace(saved);
		queueSettingsEdit(current => current with { WindowWorkspace = saved });
		Report(TranslateFormat("Workspace saved: {0} of {1} windows", saved.Length, windows.Count));
	}

	internal void RestoreWorkspace()
	{
		if (_disposed || !HasWorkspace) return;
		var monitors = Win32NativeApi.EnumerateMonitors();
		var windows = TaskViewSource.Collect(_desktops).ToDictionary(w => (long)w.Handle);
		int restored = 0;
		foreach (var saved in _workspace)
		{
			if (windows.TryGetValue(saved.Handle, out var window) && TaskViewWorkspace.Restore(window, saved, monitors)) restored++;
		}
		_placementPending |= restored > 0;
		Report(TranslateFormat("Restored {0} of {1} windows", restored, _workspace.Length));
	}

	internal TaskViewDrop? DragOver(TaskViewWindow origin, TaskViewSource source, Point screenPoint)
	{
		if (_disposed) return null;
		foreach (var screen in _screens)
		{
			if (screen.LocalPoint(screenPoint) is not { } local) continue;
			if (_dropScreen != screen) ClearDrop();
			_dropScreen = screen;
			return screen.PreviewDropTarget(source, local, origin != screen);
		}
		ClearDrop();
		return null;
	}

	internal void ClearDrop()
	{
		_dropScreen?.ClearDrop();
		_dropScreen = null;
	}

	internal void Drop(TaskViewSource source, TaskViewDrop drop)
	{
		if (_disposed || !source.Alive || !_desktops.IsOnCurrentDesktop(source.Handle)) return;
		if (drop.Desktop is Guid desktop) { Move(source, desktop); return; }
		if (drop.Target.CurrentMonitor() is not { } monitor || TaskViewWorkspace.Capture(source) is not { } placement ||
			!TaskViewWorkspace.Place(source, placement, monitor, drop.Zone))
		{
			Report(Translate("Windows couldn't move this window."));
			return;
		}
		_placementPending = true;
		drop.Target.Report(Translate(drop.Zone?.Label ?? "Moved to this display"));
	}
}
