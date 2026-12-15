using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarBadgeReader : IDisposable
{
	private const int PollIntervalMs = 8000;

	private const string TaskbarButtonClassName = "Taskbar.TaskListButtonAutomationPeer";

	private const string OverlayIconAutomationId = "OverlayIcon";

	private const string ContentBridgeClassName = "Windows.UI.Composition.DesktopWindowContentBridge";

	private static readonly IReadOnlySet<string> EmptyBadgeKeys = new HashSet<string>();

	private static readonly string LocalAppDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

	private readonly Action _onBadgesChanged;

	private readonly AutoResetEvent _stopSignal = new AutoResetEvent(initialState: false);

	private readonly Thread _pollThread;

	private volatile bool _stopRequested;

	private volatile IReadOnlySet<string> _badgedAppKeys = EmptyBadgeKeys;

	private bool _loggedReadFailure;

	private bool _loggedInitialRead;

	private volatile int[] _taskProcessIds = Array.Empty<int>();

	private readonly long _readerStartFileTimeUtc = DateTime.UtcNow.ToFileTimeUtc();

	private readonly Dictionary<int, bool> _mayPredateReaderByProcessId = new Dictionary<int, bool>();

	private const uint ProcessQueryLimitedInformation = 4096u;

	public TaskbarBadgeReader(Action onBadgesChanged)
	{
		_onBadgesChanged = onBadgesChanged;
		_pollThread = new Thread(PollExplorerBadges)
		{
			IsBackground = true,
			Name = "Taskbar badges (Windows' taskbar)"
		};
		_pollThread.Start();
	}

	public IReadOnlySet<string> BadgedAppKeys => _badgedAppKeys;

	public void SetProcessIds(int[] processIds)
	{
		_taskProcessIds = processIds;
	}

	private bool ShouldReadExplorerBadges()
	{
		int shellProcessId = GetShellProcessId();
		int[] processIds = _taskProcessIds;
		foreach (int processId in processIds)
		{
			if (processId == shellProcessId || processId == Environment.ProcessId)
			{
				continue;
			}
			if (!_mayPredateReaderByProcessId.TryGetValue(processId, out var mayPredateReader))
			{
				mayPredateReader = PredatesReaderOrStartTimeUnknown(processId, _readerStartFileTimeUtc);
				if (_mayPredateReaderByProcessId.Count > 512)
				{
					_mayPredateReaderByProcessId.Clear();
				}
				_mayPredateReaderByProcessId[processId] = mayPredateReader;
			}
			if (mayPredateReader)
			{
				return true;
			}
		}
		return false;
	}

	private static int GetShellProcessId()
	{
		nint shellWindow = GetShellWindow();
		if (shellWindow == 0 || Win32NativeApi.GetWindowThreadProcessId(shellWindow, out var processId) == 0)
		{
			return -1;
		}
		return (int)processId;
	}

	private static bool PredatesReaderOrStartTimeUnknown(int processId, long readerStartFileTimeUtc)
	{
		nint processHandle = OpenProcess(4096u, false, processId);
		if (processHandle == 0)
		{
			return true;
		}
		try
		{
			return !GetProcessTimes(processHandle, out long creationTime, out _, out _, out _) || creationTime < readerStartFileTimeUtc;
		}
		finally
		{
			CloseHandle(processHandle);
		}
	}

	private void PollExplorerBadges()
	{
		while (!_stopRequested)
		{
			try
			{
				IReadOnlySet<string> badgeKeys;
				int buttonCount;
				if (ShouldReadExplorerBadges())
				{
					(badgeKeys, buttonCount) = ReadExplorerBadges();
				}
				else
				{
					badgeKeys = EmptyBadgeKeys;
					buttonCount = -1;
				}
				if (!_loggedInitialRead && buttonCount >= 0)
				{
					_loggedInitialRead = true;
					AppLogger.Log($"Taskbar: Windows' taskbar read for badges: {buttonCount} buttons, {badgeKeys.Count} keys with a badge");
				}
				if (!badgeKeys.SetEquals(_badgedAppKeys))
				{
					_badgedAppKeys = badgeKeys;
					AppLogger.Log($"Taskbar: badges only Windows' taskbar was told of: {badgeKeys.Count} app keys");
					_onBadgesChanged();
				}
			}
			catch (Exception exception) when (exception is ElementNotAvailableException || exception is COMException || exception is InvalidOperationException || exception is TimeoutException || exception is ArgumentException)
			{
				if (!_loggedReadFailure)
				{
					AppLogger.Log("Taskbar: Windows' taskbar could not be read for badges: " + exception.Message);
				}
				_loggedReadFailure = true;
			}
			_stopSignal.WaitOne(8000);
		}
	}

	private static (IReadOnlySet<string> Badged, int Buttons) ReadExplorerBadges()
	{
		nint taskbarWindow = FindExplorerTaskbarWindow();
		if (taskbarWindow == 0)
		{
			return (Badged: EmptyBadgeKeys, Buttons: 0);
		}
		nint contentBridge = Win32NativeApi.FindWindowEx(taskbarWindow, 0, "Windows.UI.Composition.DesktopWindowContentBridge", null);
		CacheRequest cacheRequest = new CacheRequest();
		cacheRequest.TreeFilter = Automation.RawViewCondition;
		cacheRequest.TreeScope = TreeScope.Element | TreeScope.Descendants;
		cacheRequest.AutomationElementMode = AutomationElementMode.None;
		cacheRequest.Add(AutomationElement.AutomationIdProperty);
		cacheRequest.Add(AutomationElement.ClassNameProperty);
		AutomationElement automationElement;
		using (cacheRequest.Activate())
		{
			automationElement = AutomationElement.FromHandle((contentBridge != 0) ? contentBridge : taskbarWindow);
		}
		HashSet<string>? badged = null;
		int buttonCount = 0;
		CollectBadgedAppKeys(automationElement, ref badged, ref buttonCount);
		return (Badged: badged ?? EmptyBadgeKeys, Buttons: buttonCount);
	}

	private static void CollectBadgedAppKeys(AutomationElement parent, ref HashSet<string>? badged, ref int buttonCount)
	{
		foreach (AutomationElement cachedChild in parent.CachedChildren)
		{
			AutomationElement.AutomationElementInformation cached = cachedChild.Cached;
			if (cached.ClassName == "Taskbar.TaskListButtonAutomationPeer")
			{
				buttonCount++;
				if (!HasOverlayIcon(cachedChild))
				{
					continue;
				}
				foreach (string item in TrayAppResolver.GetAppKeysFromAutomationId(cached.AutomationId, LocalAppDataDirectory))
				{
					(badged ?? (badged = new HashSet<string>())).Add(item);
				}
			}
			else
			{
				CollectBadgedAppKeys(cachedChild, ref badged, ref buttonCount);
			}
		}
	}

	private static bool HasOverlayIcon(AutomationElement button)
	{
		foreach (AutomationElement cachedChild in button.CachedChildren)
		{
			if (cachedChild.Cached.AutomationId == "OverlayIcon")
			{
				return true;
			}
		}
		return false;
	}

	internal static nint FindExplorerTaskbarWindow()
	{
		nint shellWindow = GetShellWindow();
		if (shellWindow == 0 || Win32NativeApi.GetWindowThreadProcessId(shellWindow, out var shellProcessId) == 0)
		{
			return 0;
		}
		for (nint trayWindow = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null); trayWindow != 0; trayWindow = Win32NativeApi.FindWindowEx(0, trayWindow, "Shell_TrayWnd", null))
		{
			if (Win32NativeApi.GetWindowThreadProcessId(trayWindow, out var ownerProcessId) != 0 && ownerProcessId == shellProcessId)
			{
				return trayWindow;
			}
		}
		return 0;
	}

	public void Dispose()
	{
		_stopRequested = true;
		_stopSignal.Set();
	}

	[DllImport("user32.dll", EntryPoint = "GetShellWindow")]
	private static extern nint GetShellWindow();

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessTimes")]
	private static extern bool GetProcessTimes(nint processHandle, out long creationTime, out long exitTime, out long kernelTime, out long userTime);
}
