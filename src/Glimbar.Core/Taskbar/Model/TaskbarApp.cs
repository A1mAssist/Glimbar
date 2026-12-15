using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public sealed record TaskbarApp
{
	public string AppKey { get; set; }

	public string Name { get; set; }

	public string? LaunchPath { get; set; }

	public IReadOnlyList<TaskWindow> Windows { get; set; }

	public bool IsPinned { get; set; }

	public TaskbarApp(string appKey, string name, string? launchPath, IReadOnlyList<TaskWindow> windows, bool isPinned)
	{
		this.AppKey = appKey;
		this.Name = name;
		this.LaunchPath = launchPath;
		this.Windows = windows;
		this.IsPinned = isPinned;

	}

	public bool IsRunning => Windows.Count > 0;

	public bool IsActive => Windows.Any((TaskWindow window) => window.IsActive);

	public bool IsFlashing => Windows.Any((TaskWindow window) => window.IsFlashing);

	public TaskProgress Progress => TaskProgress.AggregateWindowProgress(Windows);

	public void Deconstruct(
		out string appKey,
		out string name,
		out string? launchPath,
		out IReadOnlyList<TaskWindow> windows,
		out bool isPinned)
	{
		appKey = AppKey;
		name = Name;
		launchPath = LaunchPath;
		windows = Windows;
		isPinned = IsPinned;
	}
}
