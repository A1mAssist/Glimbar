using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Core.Taskbar;

namespace Glimbar.Platform.Interop;

internal sealed class TaskbarFlyoutWatcher
{
	private struct TaskbarFlyoutMessage
	{
		public nint Window;

		public uint Id;

		public nint WParam;

		public nint LParam;

		public uint Time;

		public int X;

		public int Y;

		public uint Reserved;
	}

	private delegate void WinEventProc(nint eventHook, uint eventType, nint hwnd, int objectId, int childId, uint eventThreadId, uint eventTimeMs);

	private const int MaxLoggedClosures = 10;

	private const int PollIntervalMs = 100;

	private const int PollTimeoutMs = 30000;

	private const string ContentAutomationId = "ContentText";

	private readonly object _gate = new object();

	private readonly WinEventProc _dialogCallback;

	private uint _threadId;

	private bool _enabled;

	private string? _autoHideMessage;

	private string? _dialogTitle;

	private int _closedCount;

	private readonly HashSet<nint> _ignoredDialogs = new HashSet<nint>();

	private readonly HashSet<nint> _closeRequests = new HashSet<nint>();

	private readonly Dictionary<nint, long> _firstSeenAt = new Dictionary<nint, long>();

	private nuint _pollTimer;

	private long _pollStartedAt;

	private long _lastScreenChangeAt = long.MinValue;

	private const uint EventSystemDialogStart = 16u;

	private const uint SkipOwnProcess = 2u;

	private const uint WmClose = 16u;

	private const uint WmQuit = 18u;

	private const uint WmTimer = 275u;

	private const uint RestartPollMessage = 32769u;

	private const uint GetOwner = 4u;

	private const string DialogClassName = "#32770";

	private const uint LoadAsDataFile = 2u;

	private const uint LoadAsImageResource = 32u;

	public void NotifyDisplayChanged()
	{
		Interlocked.Exchange(ref _lastScreenChangeAt, Environment.TickCount64);
		lock (_gate)
		{
			if (_threadId != 0)
			{
				PostThreadMessageW(_threadId, RestartPollMessage, 0, 0);
			}
		}
	}

	public TaskbarFlyoutWatcher()
	{
		_dialogCallback = OnDialogOpened;
	}

	public void SetEnabled(bool enabled)
	{
		lock (_gate)
		{
			if (enabled != _enabled)
			{
				_enabled = enabled;
				if (enabled)
				{
					Thread thread = new Thread(RunMessageLoop, 262144);
					thread.IsBackground = true;
					thread.Name = "Glimbar Windows' taskbar box";
					thread.Start();
				}
				else if (_threadId != 0)
				{
					PostThreadMessageW(_threadId, WmQuit, 0, 0);
				}
			}
		}
	}

	private void RunMessageLoop()
	{
		PeekMessageW(out var _, 0, 0u, 0u, 0u);
		lock (_gate)
		{
			if (!_enabled || _threadId != 0)
			{
				return;
			}
			_threadId = GetCurrentThreadId();
		}
		nint dialogHook = 0;
		try
		{
			dialogHook = SetWinEventHook(EventSystemDialogStart, EventSystemDialogStart, 0, _dialogCallback, 0u, 0u, SkipOwnProcess);
			StartPolling(Environment.TickCount64);
			TaskbarFlyoutMessage message;
			while (GetMessageW(out message, 0, 0u, 0u) > 0)
			{
				if (message.Id == WmTimer && message.Window == 0)
				{
					CheckDialogs();
				}
				else if (message.Id == RestartPollMessage && message.Window == 0)
				{
					StartPolling(Environment.TickCount64);
				}
				else
				{
					DispatchMessageW(in message);
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: watching for Windows' box: " + exception.Message);
		}
		finally
		{
			if (dialogHook != 0)
			{
				UnhookWinEvent(dialogHook);
			}
			StopPolling();
			_ignoredDialogs.Clear();
			bool restart;
			lock (_gate)
			{
				_threadId = 0u;
				restart = _enabled;
				_enabled = false;
			}
			if (restart)
			{
				SetEnabled(true);
			}
		}
	}

	private void OnDialogOpened(nint eventHook, uint eventType, nint hwnd, int objectId, int childId, uint eventThreadId, uint eventTimeMs)
	{
		try
		{
			if (IsTaskbarDialog(hwnd))
			{
				_ignoredDialogs.Remove(hwnd);
				StartPolling(Environment.TickCount64);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: Windows' box: " + exception.Message);
		}
	}

	private void StartPolling(long nowMs)
	{
		_pollStartedAt = nowMs;
		if (_pollTimer == 0)
		{
			_pollTimer = SetTimer(0, 0u, PollIntervalMs, 0);
		}
	}

	private void StopPolling()
	{
		if (_pollTimer != 0)
		{
			KillTimer(0, _pollTimer);
		}
		_pollTimer = 0u;
		_closeRequests.Clear();
		_firstSeenAt.Clear();
	}

	private void CheckDialogs()
	{
		bool hasPendingDialogs = false;
		try
		{
			List<nint> dialogs = new List<nint>();
			nint window = 0;
			while ((window = FindWindowExW(0, window, DialogClassName, null)) != 0)
			{
				if (!_ignoredDialogs.Contains(window) && IsWindowVisible(window) && IsTaskbarDialog(window))
				{
					dialogs.Add(window);
				}
			}
			foreach (nint dialog in dialogs)
			{
				hasPendingDialogs |= !ProcessDialog(dialog);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: Windows' box: " + exception.Message);
		}
		long elapsedMs = Environment.TickCount64 - _pollStartedAt;
		if (elapsedMs > PollTimeoutMs || (!hasPendingDialogs && elapsedMs > 1000))
		{
			StopPolling();
		}
	}

	private bool ProcessDialog(nint dialog)
	{
		_dialogTitle ??= LoadShellString(518u);
		_autoHideMessage ??= LoadShellString(705u);
		long now = Environment.TickCount64;
		if (!_firstSeenAt.TryGetValue(dialog, out long firstSeen))
			_firstSeenAt[dialog] = firstSeen = now;

		long lastScreenChange = Interlocked.Read(in _lastScreenChangeAt);
		double? secondsSinceChange = lastScreenChange == long.MinValue ? null : (now - lastScreenChange) / 1000.0;
		string title = ReadWindowTitle(dialog);
		string content = title.Length > 0 ? ReadDialogContent(dialog) : "";
		var answer = SearchBoxClassifier.ClassifyAnswer(title, _dialogTitle, content, _autoHideMessage,
			(now - firstSeen) / 1000.0, secondsSinceChange);
		if (answer == BoxAnswer.Leave)
		{
			_ignoredDialogs.Add(dialog);
			return true;
		}
		if (answer == BoxAnswer.Close)
		{
			PostMessageW(dialog, WmClose, 0, 0);
			if (_closeRequests.Add(dialog) && ++_closedCount <= MaxLoggedClosures)
			{
				string detail = content.Length > 0 ? "" : ", by its title: its text could not be read";
				AppLogger.Log($"Taskbar: closed Windows' box \"only one auto-hide toolbar per side\" (the main screen changed), {now - firstSeen} ms after it was seen{detail}; {_closedCount} so far");
			}
		}
		return false;
	}

	private static bool IsTaskbarDialog(nint dialog)
	{
		if (ReadWindowClass(dialog) != DialogClassName)
			return false;
		return ReadWindowClass(GetWindow(dialog, GetOwner)) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
	}

	private static string ReadDialogContent(nint hwnd)
	{
		try
		{
			return AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, ContentAutomationId))?.Current.Name ?? "";
		}
		catch (Exception exception) when (exception is ElementNotAvailableException || exception is COMException || exception is InvalidOperationException || exception is TimeoutException || exception is ArgumentException)
		{
			return "";
		}
	}

	private static string LoadShellString(uint resourceId)
	{
		nint explorerModule = LoadLibraryExW(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 0, LoadAsDataFile | LoadAsImageResource);
		if (explorerModule == 0)
		{
			return "";
		}
		try
		{
			StringBuilder resourceBuffer = new StringBuilder(1024);
			return (LoadStringW(explorerModule, resourceId, resourceBuffer, resourceBuffer.Capacity) > 0) ? resourceBuffer.ToString() : "";
		}
		finally
		{
			FreeLibrary(explorerModule);
		}
	}

	private static string ReadWindowTitle(nint hwnd)
	{
		StringBuilder titleBuffer = new StringBuilder(128);
		if (WindowTitleReader.Read(hwnd, titleBuffer) <= 0)
		{
			return "";
		}
		return titleBuffer.ToString();
	}

	private static string ReadWindowClass(nint hwnd)
	{
		if (hwnd == 0)
		{
			return "";
		}
		StringBuilder classBuffer = new StringBuilder(64);
		if (GetClassNameW(hwnd, classBuffer, classBuffer.Capacity) <= 0)
		{
			return "";
		}
		return classBuffer.ToString();
	}

	[DllImport("user32.dll", EntryPoint = "SetWinEventHook")]
	private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint eventHookModule, WinEventProc eventProc, uint processId, uint threadId, uint flags);

	[DllImport("user32.dll", EntryPoint = "UnhookWinEvent")]
	private static extern bool UnhookWinEvent(nint hook);

	[DllImport("user32.dll", EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out TaskbarFlyoutMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "PeekMessageW")]
	private static extern bool PeekMessageW(out TaskbarFlyoutMessage message, nint hwnd, uint filterMin, uint filterMax, uint removeMsg);

	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessageW(in TaskbarFlyoutMessage message);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
	private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "PostMessageW")]
	private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	private static extern nint GetWindow(nint hwnd, uint command);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
	private static extern nint FindWindowExW(nint parentHwnd, nint childAfter, string? className, string? windowName);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	private static extern int GetClassNameW(nint hwnd, StringBuilder buffer, int bufferLength);

	[DllImport("user32.dll", EntryPoint = "SetTimer")]
	private static extern nuint SetTimer(nint hwnd, nuint timerId, uint elapsedMs, nint timerProc);

	[DllImport("user32.dll", EntryPoint = "KillTimer")]
	private static extern bool KillTimer(nint hwnd, nuint timerId);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadStringW")]
	private static extern int LoadStringW(nint module, uint resourceId, StringBuilder buffer, int bufferLength);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryExW")]
	private static extern nint LoadLibraryExW(string fileName, nint file, uint flags);

	[DllImport("kernel32.dll", EntryPoint = "FreeLibrary")]
	private static extern bool FreeLibrary(nint moduleHandle);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();
}
