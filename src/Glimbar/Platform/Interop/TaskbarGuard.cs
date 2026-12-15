using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Microsoft.Win32;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Interop;

internal sealed class TaskbarGuard : IDisposable
{
	public enum TaskbarAutoHideMode
	{
		Normal,
		AutoHide,
		Hidden
	}

	private delegate void WinEventProc(nint eventHook, uint eventType, nint hwnd, int objectId, int childId, uint eventThreadId, uint eventTimeMs);

	private struct AppBarData
	{
		public uint Size;

		public nint Window;

		public uint CallbackMessage;

		public uint Edge;

		public NativeRect Bounds;

		public nint State;
	}

	private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

	private const uint AbmGetState = 4u;

	private const uint AbmSetState = 10u;

	private const int AutoHideFlag = 1;

	private const int HideWindow = 0;

	private const int ShowWithoutActivation = 8;

	private TaskbarAutoHideMode _autoHideMode;

	private int? _putBackPreference;

	private readonly TaskbarFlyoutWatcher _flyoutWatcher = new TaskbarFlyoutWatcher();

	private readonly HashSet<nint> _rehiddenWindows = new HashSet<nint>();

	private volatile bool _restorationHoldActive;

	private long _holdStartedAt;

	private const long HoldTimeoutMs = 300000L;

	private const int SystemShuttingDown = 8192;

	private bool _missingTaskbarLogged;

	private static bool _restorePending;

	public const string GuardSwitch = "--taskbar-guard";

	private bool _guardStarted;

	private const int GuardPollMs = 500;

	private static uint _guardedProcessId;

	private const uint AbortIfHung = 2u;

	private const uint ShellMessageTimeoutMs = 500u;

	private bool _autoHideSuppressed;

	private static readonly nint _hwndTopmost = -1;

	private const uint NoResize = 1u;

	private const uint NoMove = 2u;

	private const uint NoActivate = 16u;

	private const uint AsyncWindowPosition = 16384u;

	private const int NullRegion = 1;

	private readonly HashSet<nint> _knownTaskbars = new HashSet<nint>();

	private readonly HashSet<nint> _processedTaskbars = new HashSet<nint>();

	private nint _taskbarShowHook;

	private uint _hookedExplorerId;

	private int _hookThreadId;

	private readonly WinEventProc _onTaskbarShown;

	private const uint EventObjectShow = 32770u;

	private const uint OutOfContext = 0u;

	private const int WindowObjectId = 0;

	private const int MaxTaskbarsPerClass = 32;

	private const long SteadyGuardIntervalMs = 2000L;

	private long _nextAutoHideFlagCheckAt;

	private long _nextTaskbarScanAt;

	[ThreadStatic]
	private static char[]? _classNameBuffer;

	public bool IsHidden()
	{
		return _autoHideMode == TaskbarAutoHideMode.Hidden;
	}

	public void ApplyAutoHideMode(TaskbarAutoHideMode mode, bool hasForegroundFullscreenContent)
	{
		if (IsRestorationHoldActive())
		{
			return;
		}
		try
		{
			if (_restorePending && mode == TaskbarAutoHideMode.Normal)
			{
				int? preference = _putBackPreference;
				if (!preference.HasValue && FindTaskbarWindow() != 0)
				{
					RestoreSavedTaskbarState("now that Windows has a taskbar to set back");
				}
			}
			if (mode != TaskbarAutoHideMode.Normal)
			{
				int? preference = _putBackPreference;
				if (!preference.HasValue && !RefreshTaskbarState())
				{
					return;
				}
			}
			if (mode == _autoHideMode)
			{
				GuardSteadyState(mode, hasForegroundFullscreenContent);
				return;
			}
			if (mode != _autoHideMode)
			{
				AppLogger.Log($"Taskbar: {_autoHideMode} -> {mode}");
			}
			if (_autoHideMode == TaskbarAutoHideMode.Hidden && mode != TaskbarAutoHideMode.Hidden)
			{
				_autoHideSuppressed = true;
			}
			long now = Environment.TickCount64;
			_nextAutoHideFlagCheckAt = now + SteadyGuardIntervalMs;
			_nextTaskbarScanAt = now + SteadyGuardIntervalMs;
			switch (mode)
			{
				case TaskbarAutoHideMode.Hidden:
					UpdateAutoHideFlag(true);
					HideTaskbarWindows();
					break;
				case TaskbarAutoHideMode.AutoHide:
					RestoreTaskbarWindows();
					UpdateAutoHideFlag(true);
					break;
				default:
					if (_autoHideMode != TaskbarAutoHideMode.Normal)
					{
						RestoreTaskbar(TaskbarPutBack.OptionOff);
					}
					break;
			}
			_autoHideMode = mode;
			_flyoutWatcher.SetEnabled(mode != TaskbarAutoHideMode.Normal);
			if (mode == TaskbarAutoHideMode.Hidden)
			{
				_autoHideSuppressed = false;
			}
			else if (_autoHideSuppressed && !hasForegroundFullscreenContent)
			{
				RestoreTopmostOrder();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: " + exception.Message);
		}
	}

	private void GuardSteadyState(TaskbarAutoHideMode mode, bool hasForegroundFullscreenContent)
	{
		if (mode == TaskbarAutoHideMode.Hidden)
		{
			long now = Environment.TickCount64;
			if (now >= _nextTaskbarScanAt)
			{
				_nextTaskbarScanAt = now + SteadyGuardIntervalMs;
				if (now >= _nextAutoHideFlagCheckAt)
				{
					_nextAutoHideFlagCheckAt = now + SteadyGuardIntervalMs;
					UpdateAutoHideFlag(true);
				}
				HideTaskbarWindows();
			}
			else
			{
				RehideKnownTaskbars();
			}
			_autoHideSuppressed = false;
		}
		else if (mode == TaskbarAutoHideMode.AutoHide)
		{
			long now = Environment.TickCount64;
			if (now >= _nextAutoHideFlagCheckAt)
			{
				_nextAutoHideFlagCheckAt = now + SteadyGuardIntervalMs;
				UpdateAutoHideFlag(true);
			}
		}
		else if (_autoHideSuppressed && !hasForegroundFullscreenContent)
		{
			RestoreTopmostOrder();
		}
	}

	private void RehideKnownTaskbars()
	{
		foreach (nint taskbar in _knownTaskbars)
		{
			if (IsWindow(taskbar) && IsWindowVisible(taskbar))
			{
				ShowWindowAsync(taskbar, HideWindow);
				_rehiddenWindows.Add(taskbar);
			}
		}
	}

	public void NotifyDisplayChanged()
	{
		_flyoutWatcher.NotifyDisplayChanged();
	}

	public void RestoreOnQuit()
	{
		EndTaskbarOverride(TaskbarPutBack.Quit);
	}

	private void EndTaskbarOverride(TaskbarPutBack reason)
	{
		bool restoreZOrder = _autoHideSuppressed || _autoHideMode == TaskbarAutoHideMode.Hidden;
		RestoreTaskbar(reason);
		if (restoreZOrder)
		{
			RestoreTopmostOrder();
		}
	}

	private bool IsRestorationHoldActive()
	{
		if (!_restorationHoldActive)
		{
			return false;
		}
		if (Environment.TickCount64 - _holdStartedAt < HoldTimeoutMs)
		{
			return true;
		}
		_restorationHoldActive = false;
		SignalSessionEnd(false);
		AppLogger.Log("Taskbar: the session did not end; the taskbar follows the settings again");
		return false;
	}

	public void RestoreForSessionEnd()
	{
		if (!_restorationHoldActive)
		{
			AppLogger.Log("Taskbar: the session is ending; Windows' taskbar is put back and stays so, its note kept for the next start");
		}
		_restorationHoldActive = true;
		_holdStartedAt = Environment.TickCount64;
		SignalSessionEnd(true);
		try
		{
			EndTaskbarOverride(TaskbarPutBack.SessionEnd);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar at the session's end: " + exception.Message);
		}
	}

	public void RestoreForPackageChange(bool isAutoHide)
	{
		if (!_restorationHoldActive)
		{
			AppLogger.Log(isAutoHide ? "Taskbar: Windows is removing Glimbar; Windows' taskbar is put back and stays so" : "Taskbar: Windows is updating Glimbar; Windows' taskbar is put back until Glimbar starts again");
		}
		_restorationHoldActive = true;
		_holdStartedAt = Environment.TickCount64;
		try
		{
			EndTaskbarOverride(TaskbarPutBack.PackageChange);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar as the package changes: " + exception.Message);
		}
	}

	public void CancelSessionEnd()
	{
		if (_restorationHoldActive)
		{
			AppLogger.Log("Taskbar: the session goes on; the taskbar follows the settings again");
		}
		_restorationHoldActive = false;
		SignalSessionEnd(false);
	}

	private static void SignalSessionEnd(bool suppressed)
	{
		try
		{
			if (!EventWaitHandle.TryOpenExisting(GetSessionEndEventName(Environment.ProcessId), out EventWaitHandle? sessionEndSignal))
			{
				return;
			}
			using (sessionEndSignal)
			{
				if (suppressed)
				{
					sessionEndSignal.Set();
				}
				else
				{
					sessionEndSignal.Reset();
				}
			}
		}
		catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException || exception is WaitHandleCannotBeOpenedException)
		{
			AppLogger.Log("Taskbar: the guard could not be told of the session's end: " + exception.Message);
		}
	}

	private static string GetSessionEndEventName(int processId)
	{
		return $"Local\\Glimbar.TaskbarHeld.{processId}";
	}

	[DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
	private static extern int GetSystemMetrics(int index);

	private bool RefreshTaskbarState()
	{
		if (ReadAutoHideState(out var queryFailed) is int currentState)
		{
			_missingTaskbarLogged = false;
			int? savedState = TaskbarStateStore.ReadSavedState();
			_putBackPreference = TaskbarPutBackPreference.ResolveRestoreState(savedState, currentState);
			if (savedState is int previousState && previousState != currentState)
			{
				AppLogger.Log($"Taskbar: Windows says {currentState}, but a note says it was {previousState} before a Glimbar changed it: {previousState} is what goes back");
			}
			TaskbarStateStore.SaveState(_putBackPreference.Value);
			_restorePending = false;
			StartGuardProcess();
			return true;
		}
		if (!_missingTaskbarLogged && !queryFailed)
		{
			AppLogger.Log("Taskbar: Windows has no taskbar of its own right now; nothing is changed until it has");
		}
		_missingTaskbarLogged = !queryFailed;
		return false;
	}

	private void RestoreTaskbar(TaskbarPutBack putBack)
	{
		RestoreTaskbarWindows();
		_flyoutWatcher.SetEnabled(false);
		_autoHideMode = TaskbarAutoHideMode.Normal;
		if (_putBackPreference is not int restoreState)
		{
			return;
		}
		_putBackPreference = null;
		if (SetAutoHideState(restoreState, true))
		{
			NotifyTaskbarHidden();
			if (!TaskbarPutBackPreference.ShouldKeepSavedState(putBack))
			{
				TaskbarStateStore.DeleteSavedState();
			}
		}
		else
		{
			_restorePending = true;
			AppLogger.Log("Taskbar: Windows has no taskbar of its own to set back right now, or it did not answer; its note is kept");
		}
	}

	public static void RestoreSavedTaskbarState(string context = "after the last run ended without doing so", bool showOnly = false, TaskbarPutBack restoreReason = TaskbarPutBack.AfterLastRun)
	{
		try
		{
			if (!TaskbarStateStore.HasSavedState())
			{
				return;
			}
			foreach (nint taskbar in EnumerateTaskbarWindows())
			{
				ResetWindowRegion(taskbar);
				if (!IsWindowVisible(taskbar) && (ReadTaskbarClass(taskbar) == "Shell_TrayWnd" || IsMultiMonitorTaskbarEnabled()))
				{
					ShowWindowAsync(taskbar, ShowWithoutActivation);
				}
			}
			BringTaskbarsToTop();
			if (showOnly)
			{
				AppLogger.Log("Taskbar: shown, hiding itself (no window moves), " + context);
				return;
			}
			if (TaskbarStateStore.ReadSavedState() is int savedState)
			{
				if (!SetAutoHideState(savedState, true))
				{
					_restorePending = true;
					AppLogger.Log("Taskbar: Windows has no taskbar of its own to set back yet, or it did not answer; its note is kept (" + context + ")");
					return;
				}
				_restorePending = false;
				NotifyTaskbarHidden();
				if (TaskbarPutBackPreference.ShouldKeepSavedState(restoreReason))
				{
					AppLogger.Log("Taskbar: put back as it was " + context + "; its note is kept for the next start");
					return;
				}
				TaskbarStateStore.DeleteSavedState();
				AppLogger.Log("Taskbar: put back as it was " + context);
			}
			else
			{
				_restorePending = false;
				TaskbarStateStore.DeleteSavedState();
				AppLogger.Log("Taskbar: a note of Windows' taskbar setting lay about but held no state; Windows' taskbar is shown, its setting left as Windows has it (" + context + ")");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: recovery: " + exception.Message);
		}
	}

	public void Dispose()
	{
		RestoreOnQuit();
	}

	private void StartGuardProcess()
	{
		if (_guardStarted)
		{
			return;
		}
		string? processPath = Environment.ProcessPath;
		if (processPath == null)
		{
			return;
		}
		_guardStarted = true;
		try
		{
			Process.Start(new ProcessStartInfo(processPath, $"--taskbar-guard {Environment.ProcessId}")
			{
				UseShellExecute = false,
				CreateNoWindow = true
			})?.Dispose();
		}
		catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
		{
			AppLogger.Log("Taskbar: the guard did not start: " + exception.Message);
		}
	}

	public static int RunGuardCommand(string[] args)
	{
		if (args.Length < 2 || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId))
		{
			return 2;
		}
		EventWaitHandle? sessionEndSignal = null;
		try
		{
			sessionEndSignal = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, GetSessionEndEventName(processId));
		}
		catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException || exception is WaitHandleCannotBeOpenedException)
		{
			AppLogger.Log("Taskbar guard: no signal for the session's end could be made: " + exception.Message);
		}
		if (WaitForApplicationExit(processId) is int exitCode && exitCode != 0 && CrashTrailReader.IsRunMarkerForProcess(processId))
		{
			AppLogger.Log($"Fatal (seen by the taskbar guard): Glimbar {processId} ended without closing, exit code {CrashDumpWriter.FormatExitCode(exitCode)}");
		}
		if (Mutex.TryOpenExisting(Program.SingleInstanceMutexName, out Mutex? instanceMutex))
		{
			instanceMutex.Dispose();
			return 0;
		}
		bool sessionEnding = sessionEndSignal?.WaitOne(0) ?? false;
		sessionEndSignal?.Dispose();
		TaskbarPutBack taskbarPutBack = TaskbarPutBackPreference.ResolveRestoreReason(sessionEnding, GetSystemMetrics(SystemShuttingDown) != 0);
		if (taskbarPutBack == TaskbarPutBack.SessionEnd)
		{
			RestoreSavedTaskbarState("as Glimbar went with the session's end (the taskbar guard)", false, taskbarPutBack);
		}
		else
		{
			RestoreSavedTaskbarState("after the last run ended without doing so");
		}
		return 0;
	}

	private static int? WaitForApplicationExit(int processId)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);
			try
			{
				_ = process.Handle;
			}
			catch (Win32Exception error)
			{
				AppLogger.Log($"Taskbar guard: could not open the process handle early ({error.NativeErrorCode}), retrying at wait.");
			}
			Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
			WatchMainProcess(process, processId);
			try
			{
				return process.ExitCode;
			}
			catch (Exception error) when (error is InvalidOperationException or Win32Exception)
			{
				AppLogger.Log("Taskbar guard: Glimbar's exit code could not be read: " + error.Message);
				return null;
			}
		}
		catch (ArgumentException)
		{
			// The app exited before the guard attached. Recovery still checks the mutex.
			return null;
		}
	}

	private static void WatchMainProcess(Process process, int processId)
	{
		_guardedProcessId = (uint)processId;
		bool wasHung = false;
		using EventWaitHandle? stallSignal = OpenStallSignal(processId);
		while (!process.WaitForExit(GuardPollMs))
		{
			if (stallSignal != null && stallSignal.WaitOne(0))
			{
				ReportStall(process);
			}
			bool isHung = HasHungOverlay((uint)processId);
			if (isHung && !wasHung)
			{
				wasHung = true;
				RestoreSavedTaskbarState("while Glimbar does not respond (the taskbar guard)", true);
			}
			else if (!isHung & wasHung)
			{
				wasHung = false;
				AppLogger.Log("Taskbar guard: Glimbar responds again and takes the taskbar back");
			}
		}
	}

	private static EventWaitHandle? OpenStallSignal(int processId)
	{
		try
		{
			return new EventWaitHandle(initialState: false, EventResetMode.AutoReset, StallDumpReader.GetStallEventName(processId));
		}
		catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException || exception is WaitHandleCannotBeOpenedException)
		{
			AppLogger.Log("Taskbar guard: no signal for a stall could be made: " + exception.Message);
			return null;
		}
	}

	private static void ReportStall(Process process)
	{
		try
		{
			StallDumpReader.LogStalledThreads(process);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar guard: the stall could not be looked at: " + exception.Message);
		}
	}

	private static bool HasHungOverlay(uint processId)
	{
		bool foundHungOverlay = false;
		EnumWindows((window, _) =>
		{
			if (GetWindowThreadProcessId(window, out var ownerId) != 0 && ownerId == processId &&
				IsWindowVisible(window) && IsOverlayWindow(window) && IsHungAppWindow(window))
			{
				foundHungOverlay = true;
				return false;
			}
			return true;
		}, 0);
		return foundHungOverlay;
	}

	[DllImport("user32.dll", EntryPoint = "IsHungAppWindow")]
	private static extern bool IsHungAppWindow(nint hwnd);

	private static bool IsOverlayWindow(nint hwnd)
	{
		char[] classBuffer = new char[32];
		int length = GetClassNameW(hwnd, classBuffer, classBuffer.Length);
		return classBuffer.AsSpan(0, Math.Max(0, length)).SequenceEqual("Glimbar.Overlay");
	}

	private static void UpdateAutoHideFlag(bool autoHide)
	{
		if (ReadAutoHideState() is int currentState)
		{
			int updatedState = autoHide ? currentState | AutoHideFlag : currentState & ~AutoHideFlag;
			if (updatedState != currentState)
			{
				SetAutoHideState(updatedState, false);
			}
		}
	}

	private static int? ReadAutoHideState()
	{
		return ReadAutoHideState(out _);
	}

	private static int? ReadAutoHideState(out bool queryFailed)
	{
		queryFailed = false;
		nint taskbar = FindTaskbarWindow();
		if (taskbar == 0)
		{
			return null;
		}
		if (ExplorerCallThrottle.TryInvoke("the question of its taskbar's setting", () =>
		{
			AppBarData appBar = new AppBarData
			{
				Size = (uint)Marshal.SizeOf<AppBarData>(),
				Window = taskbar
			};
			return (int)SHAppBarMessage(AbmGetState, ref appBar);
		}, out var state))
		{
			return state;
		}
		queryFailed = true;
		return null;
	}

	private static void NotifyTaskbarHidden()
	{
		nint taskbar = FindTaskbarWindow();
		if (taskbar != 0 && SendMessageTimeoutW(taskbar, 26u, 0, "TraySettings", AbortIfHung, ShellMessageTimeoutMs, out var _) == 0)
		{
			AppLogger.Log("Taskbar: Explorer did not take the notice to write its taskbar's setting (it is busy); the registry may keep an older one");
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
	private static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, string text, uint flags, uint timeout, out nint result);

	private static bool SetAutoHideState(int state, bool persist = false)
	{
		nint taskbar = FindTaskbarWindow();
		if (taskbar == 0)
		{
			return false;
		}
		if (!ExplorerCallThrottle.TryInvokeAction(persist ? "Windows' taskbar setting given back" : "its taskbar's setting", () =>
		{
			AppBarData appBar = new AppBarData
			{
				Size = (uint)Marshal.SizeOf<AppBarData>(),
				Window = taskbar,
				State = state
			};
			SHAppBarMessage(AbmSetState, ref appBar);
		}, persist, persist ? ExplorerCallThrottle.GetRestoreTimeoutMs() : 250))
		{
			return !persist;
		}
		return true;
	}

	private static nint FindTaskbarWindow()
	{
		return EnumerateTaskbarWindows().FirstOrDefault((nint hwnd) => ReadTaskbarClass(hwnd) == "Shell_TrayWnd");
	}

	public static nint GetPrimaryTaskbarHandle()
	{
		return FindTaskbarWindow();
	}

	private void HideTaskbarWindows()
	{
		foreach (nint taskbar in EnumerateTaskbarWindows())
		{
			if ((_knownTaskbars.Add(taskbar) || !HasEmptyRegion(taskbar)) && !_processedTaskbars.Contains(taskbar) && !TryApplyEmptyRegion(taskbar))
			{
				_processedTaskbars.Add(taskbar);
			}
			if (IsWindowVisible(taskbar))
			{
				ShowWindowAsync(taskbar, HideWindow);
				_rehiddenWindows.Add(taskbar);
			}
		}
		EnsureTaskbarShowHook();
	}

	private void RestoreTaskbarWindows()
	{
		RemoveTaskbarShowHook();
		foreach (nint taskbar in _knownTaskbars)
		{
			if (IsWindow(taskbar))
			{
				ResetWindowRegion(taskbar);
			}
		}
		_knownTaskbars.Clear();
		foreach (nint hiddenTaskbar in _rehiddenWindows)
		{
			if (IsWindow(hiddenTaskbar) && !IsWindowVisible(hiddenTaskbar))
			{
				ShowWindowAsync(hiddenTaskbar, ShowWithoutActivation);
			}
		}
		_rehiddenWindows.Clear();
	}

	private void RestoreTopmostOrder()
	{
		_autoHideSuppressed = false;
		BringTaskbarsToTop();
	}

	private static void BringTaskbarsToTop()
	{
		foreach (nint taskbar in EnumerateTaskbarWindows())
		{
			SetWindowPos(taskbar, _hwndTopmost, 0, 0, 0, 0, NoResize | NoMove | NoActivate | AsyncWindowPosition);
		}
		AppLogger.Log("Taskbar: Windows' taskbar is back on top of the windows");
	}

	private static bool TryApplyEmptyRegion(nint hwnd)
	{
		if (!ExplorerCallThrottle.TryInvoke("its taskbar's window region", () =>
		{
			nint emptyRegion = CreateRectRgn(0, 0, 0, 0);
			if (SetWindowRgn(hwnd, emptyRegion, true) != 0)
			{
				return true;
			}
			DeleteObject(emptyRegion);
			return false;
		}, out var regionApplied))
		{
			return true;
		}
		if (regionApplied)
		{
			return true;
		}
		AppLogger.Log("Taskbar: Windows refused to clip its taskbar; it is hidden only");
		return false;
	}

	private static void ResetWindowRegion(nint hwnd)
	{
		ExplorerCallThrottle.TryInvokeAction("its taskbar's whole window back", () =>
		{
			SetWindowRgn(hwnd, 0, true);
		}, true, ExplorerCallThrottle.GetRestoreTimeoutMs());
	}

	private static bool HasEmptyRegion(nint hwnd)
	{
		nint region = CreateRectRgn(0, 0, 0, 0);
		try
		{
			return GetWindowRgn(hwnd, region) == NullRegion;
		}
		finally
		{
			DeleteObject(region);
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowRgn")]
	private static extern int GetWindowRgn(nint hwnd, nint region);

	public TaskbarGuard()
	{
		_onTaskbarShown = OnTaskbarShown;
	}

	private void EnsureTaskbarShowHook()
	{
		nint taskbar = FindTaskbarWindow();
		if (taskbar != 0 && GetWindowThreadProcessId(taskbar, out var explorerId) != 0 && (explorerId != _hookedExplorerId || _taskbarShowHook == 0))
		{
			RemoveTaskbarShowHook();
			if (_taskbarShowHook == 0)
			{
				_taskbarShowHook = SetWinEventHook(EventObjectShow, EventObjectShow, 0, _onTaskbarShown, explorerId, 0u, OutOfContext);
				_hookedExplorerId = ((_taskbarShowHook != 0) ? explorerId : 0u);
				_hookThreadId = Environment.CurrentManagedThreadId;
			}
		}
	}

	private void RemoveTaskbarShowHook()
	{
		if (_taskbarShowHook != 0 && Environment.CurrentManagedThreadId == _hookThreadId)
		{
			if (!UnhookWinEvent(_taskbarShowHook))
			{
				AppLogger.Log("Taskbar: Windows kept the watch on Explorer; it stays, doing nothing while the taskbar shows");
				return;
			}
			_taskbarShowHook = 0;
			_hookedExplorerId = 0u;
		}
	}

	private void OnTaskbarShown(nint eventHook, uint eventType, nint hwnd, int objectId, int childId, uint eventThreadId, uint eventTimeMs)
	{
		try
		{
			if (objectId == WindowObjectId && _autoHideMode == TaskbarAutoHideMode.Hidden && _knownTaskbars.Contains(hwnd))
			{
				ShowWindowAsync(hwnd, HideWindow);
				_rehiddenWindows.Add(hwnd);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: hiding it again: " + exception.Message);
		}
	}

	private static List<nint> EnumerateTaskbarWindows()
	{
		var windows = new List<nint>();
		uint processId = (uint)Environment.ProcessId;
		uint guardedProcessId = _guardedProcessId;
		ReadOnlySpan<string> classes = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];
		foreach (string className in classes)
		{
			nint window = 0;
			for (int index = 0; index < MaxTaskbarsPerClass; index++)
			{
				window = Win32NativeApi.FindWindowEx(0, window, className, null);
				if (window == 0)
					break;
				if (GetWindowThreadProcessId(window, out var ownerId) != 0 &&
					ownerId != processId && ownerId != guardedProcessId)
					windows.Add(window);
			}
		}
		return windows;
	}

	private static string ReadTaskbarClass(nint hwnd)
	{
		char[] buffer = _classNameBuffer ??= new char[32];
		int length = GetClassNameW(hwnd, buffer, buffer.Length);
		ReadOnlySpan<char> name = buffer.AsSpan(0, Math.Max(0, length));
		return name switch
		{
			"Shell_TrayWnd" => "Shell_TrayWnd",
			"Shell_SecondaryTrayWnd" => "Shell_SecondaryTrayWnd",
			_ => ""
		};
	}

	private static bool IsMultiMonitorTaskbarEnabled()
	{
		using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced");
		return registryKey?.GetValue("MMTaskbarEnabled") is int enabled && enabled != 0;
	}

	[DllImport("shell32.dll", EntryPoint = "SHAppBarMessage")]
	private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	private static extern int GetClassNameW(nint hwnd, char[] buffer, int bufferLength);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	private static extern bool ShowWindowAsync(nint hwnd, int command);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "SetWindowRgn")]
	private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);

	[DllImport("user32.dll", EntryPoint = "SetWindowPos")]
	private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

	[DllImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	private static extern bool DeleteObject(nint gdiObject);

	[DllImport("user32.dll", EntryPoint = "SetWinEventHook")]
	private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint eventHookModule, WinEventProc eventProc, uint processId, uint threadId, uint flags);

	[DllImport("user32.dll", EntryPoint = "UnhookWinEvent")]
	private static extern bool UnhookWinEvent(nint hook);
}
