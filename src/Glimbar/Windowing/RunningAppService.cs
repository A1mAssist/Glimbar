using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.Core.Security;

namespace Glimbar.Windowing;

internal sealed record ProcessRunningApp
{
	public string Process { get; set; }

	public string Name { get; set; }

	public string? Path { get; set; }

	public ProcessRunningApp(string process, string name, string? path)
	{
		Process = process;
		Name = name;
		Path = path;
	}

	public void Deconstruct(out string process, out string name, out string? path)
	{
		process = Process;
		name = Name;
		path = Path;
	}
}

internal sealed class RunningAppService
{
	private readonly Dictionary<string, ImageSource?> _processIconCache = new(StringComparer.OrdinalIgnoreCase);
	private static readonly HashSet<string> _excludedProcessNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"applicationframehost",
		"textinputhost",
		"shellexperiencehost",
		"startmenuexperiencehost",
		"searchhost",
		"searchapp",
		"lockapp",
		"shellhost"
	};
	private IReadOnlyList<ProcessRunningApp>? _runningAppsCache;

	internal IReadOnlyList<ProcessRunningApp> CachedApps => _runningAppsCache ?? Array.Empty<ProcessRunningApp>();

	internal bool HasCachedApps => _runningAppsCache is not null;

	internal void SetRunningApps(IReadOnlyList<ProcessRunningApp> runningApps) => _runningAppsCache = runningApps;

	internal void ClearCache()
	{
		lock (_processIconCache)
		{
			_processIconCache.Clear();
		}
		_runningAppsCache = null;
	}

	internal IReadOnlyList<ProcessRunningApp> GetRunningAppsForPicker()
	{
		IReadOnlyList<ProcessRunningApp> readOnlyList = EnumerateRunningApps();
		foreach (ProcessRunningApp item in readOnlyList)
		{
			GetProcessIcon(item.Path);
		}
		return readOnlyList;
	}

	internal static IReadOnlyList<ProcessRunningApp> EnumerateRunningApps()
	{
		int processId = Environment.ProcessId;
		Dictionary<string, ProcessRunningApp> dictionary = new Dictionary<string, ProcessRunningApp>(StringComparer.OrdinalIgnoreCase);
		Process[] processes = Process.GetProcesses();
		foreach (Process process in processes)
		{
			using (process)
			{
				try
				{
					if (process.Id == processId || process.MainWindowHandle == 0 || string.IsNullOrEmpty(process.MainWindowTitle))
					{
						continue;
					}
					string processName = ProcessNameMatcher.NormalizeProcessName(process.ProcessName);
					if (dictionary.ContainsKey(processName) || _excludedProcessNames.Contains(processName))
					{
						continue;
					}
					string? executablePath = null;
					string displayName = "";
					try
					{
						executablePath = process.MainModule?.FileName;
						if (executablePath != null)
						{
							FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(executablePath);
							displayName = (versionInfo.FileDescription ?? "").Trim();
							if (displayName.Length == 0)
							{
								displayName = (versionInfo.ProductName ?? "").Trim();
							}
							if (displayName.StartsWith("Microsoft® Windows®", StringComparison.Ordinal))
							{
								displayName = process.MainWindowTitle.Trim();
							}
						}
					}
					catch (Exception)
					{
						// Some processes deny access to their executable metadata.
						displayName = process.ProcessName;
					}
					dictionary[processName] = new ProcessRunningApp(processName, (displayName.Length > 0) ? displayName : process.ProcessName, executablePath);
				}
				catch (InvalidOperationException)
				{
					// The process exited while its window was being inspected.
					continue;
				}
			}
		}
		List<ProcessRunningApp> list = new List<ProcessRunningApp>();
		list.AddRange(dictionary.Values.OrderBy((ProcessRunningApp app) => app.Name, StringComparer.CurrentCultureIgnoreCase));
		return list.AsReadOnly();
	}

	internal (string Name, ImageSource? Icon) ResolveRunningApp(string processName, IReadOnlyList<ProcessRunningApp> apps)
	{
		ProcessRunningApp? match = apps.FirstOrDefault((ProcessRunningApp candidate) => string.Equals(candidate.Process, processName, StringComparison.OrdinalIgnoreCase));
		if (match is null)
		{
			return (Name: (processName.Length == 0) ? GlimbarLocalization.Translate("No app chosen") : processName, Icon: null);
		}
		return (Name: match.Name, Icon: GetProcessIcon(match.Path));
	}

	internal ImageSource? GetProcessIcon(string? processPath)
	{
		if (processPath == null)
		{
			return null;
		}
		lock (_processIconCache)
		{
			if (_processIconCache.TryGetValue(processPath, out ImageSource? value))
			{
				return value;
			}
		}
		ImageSource? imageSource = null;
		try
		{
			using Icon? icon = Icon.ExtractAssociatedIcon(processPath);
			if (icon != null)
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
		}
		catch (Exception)
		{
			imageSource = null;
		}
		lock (_processIconCache)
		{
			_processIconCache[processPath] = imageSource;
			return imageSource;
		}
	}

	internal string GetRunningAppName(string appId) => ResolveRunningApp(appId, CachedApps).Name;
}
