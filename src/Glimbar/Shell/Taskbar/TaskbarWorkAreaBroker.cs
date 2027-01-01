using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Graphics;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarWorkAreaBroker : IDisposable
{
	public record struct WorkAreaReport(NativeRect Screen, int Height, NativeRect Whole);

	private struct LastInputInfo
	{
		public uint _size;

		public uint _time;
	}

	private const long _revealCooldownMs = 15000L;

	private const long _retryDelayMs = 2000L;

	private const int _maxAttempts = 3;

	private const long ExtendedCooldownMs = 600000L;

	private const uint _sendTimeoutMs = 1000u;

	private const uint _releaseTimeoutMs = 300u;

	private readonly Lock _gate = new Lock();

	private readonly List<(NativeRect Screen, int Height)> _requestedRooms = new List<(NativeRect, int)>();

	private long _lastRequestTicks;

	private WorkAreaReport[] _reports = Array.Empty<WorkAreaReport>();

	private int _activeWorkers;

	private volatile bool _revealInProgress;

	private long _lastRevealTicks;

	private long _cooldownUntilTicks;

	private int _requestGeneration;

	private int _reportCount;

	private nint _taskbarWindow;

	private const int _lockTimeoutMs = 1500;

	private const uint _spiSetWorkArea = 47u;

	private const uint _wmSettingChange = 26u;

	private const uint _sendMessageAbortIfHung = 2u;

	public void UpdateRooms(List<(NativeRect Screen, int Height)> rooms, bool force)
	{
		long nowTicks = Environment.TickCount64;
		if (!RoomsEqual(_requestedRooms, rooms))
		{
			_requestedRooms.Clear();
			_requestedRooms.AddRange(rooms);
			_lastRequestTicks = nowTicks;
		}
		WorkAreaReport[] reports = Volatile.Read(in _reports);
		if (reports.Length != 0 && Volatile.Read(in _activeWorkers) == 0 && !IsWindow(_taskbarWindow))
		{
			reports = Array.Empty<WorkAreaReport>();
			Volatile.Write(ref _reports, reports);
			_lastRequestTicks = nowTicks;
		}
		bool reportsMatch = ReportsMatch(reports, _requestedRooms);
		if (reportsMatch && !_revealInProgress && reports.Length != 0 && nowTicks - Volatile.Read(in _lastRevealTicks) >= 900000
			&& TaskbarRevealTiming.IsIdleRevealDue(nowTicks - Volatile.Read(in _lastRevealTicks), GetLastInputAgeMs()))
		{
			_revealInProgress = true;
		}
		if ((reportsMatch && !_revealInProgress)
			|| !TaskbarRevealTiming.ShouldRequestWorkAreaUpdate(reportsMatch, _revealInProgress, force, Volatile.Read(in _activeWorkers) != 0,
				nowTicks < Volatile.Read(in _cooldownUntilTicks), nowTicks - _lastRequestTicks, nowTicks - Volatile.Read(in _lastRevealTicks))
			|| Interlocked.CompareExchange(ref _activeWorkers, 1, 0) != 0)
		{
			return;
		}
		_revealInProgress = false;
		StartRoomUpdate();
	}

	// Only capture a room snapshot and the worker state when a change is due.
	private void StartRoomUpdate()
	{
		var roomSnapshot = _requestedRooms.ToArray();
		int generation = Volatile.Read(in _requestGeneration);
		Thread thread = new Thread(() =>
		{
			try
			{
				ApplyRooms(roomSnapshot, generation);
			}
			catch (Exception exception)
			{
				_revealInProgress = true;
				Volatile.Write(ref _cooldownUntilTicks, Environment.TickCount64 + 15000);
				AppLogger.Log("Taskbar: telling Explorer of Start's room failed: " + exception.Message);
			}
			finally
			{
				Volatile.Write(ref _activeWorkers, 0);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Start room";
		thread.Start();
	}

	public void OnWorkAreaChanged()
	{
		WorkAreaReport[] reports = Volatile.Read(in _reports);
		if (reports.Length == 0 || Volatile.Read(in _activeWorkers) != 0)
		{
			return;
		}
		foreach (WorkAreaReport report in reports)
		{
			if (GetMonitorWorkArea(report.Screen) is not { } current || !RectEquals(current, report.Whole))
			{
				_revealInProgress = true;
				break;
			}
		}
	}

	public void Release()
	{
		_lastRequestTicks = Environment.TickCount64;
		Interlocked.Increment(ref _requestGeneration);
		if (!_gate.TryEnter(1500))
		{
			AppLogger.Log("Taskbar: Explorer is still being told of Start's room; it keeps that until its taskbar changes");
			return;
		}
		try
		{
			if (Volatile.Read(in _reports).Length != 0)
			{
				SendWorkAreaChange(300u);
				Volatile.Write(ref _reports, Array.Empty<WorkAreaReport>());
				_revealInProgress = false;
			}
		}
		finally
		{
			_gate.Exit();
		}
	}

	private void ApplyRooms((NativeRect Screen, int Height)[] rooms, int generation)
	{
		using (_gate.EnterScope())
		using (TaskbarAppBar.WorkAreaGate.EnterScope())
		{
			if (generation != Volatile.Read(in _requestGeneration))
			{
				return;
			}
			nint taskbarWindow = GetTaskbarWindow();
			if (taskbarWindow == 0)
			{
				_revealInProgress = true;
				Volatile.Write(ref _cooldownUntilTicks, Environment.TickCount64 + 2000);
				return;
			}
			long startupGraceMs = TaskbarRevealTiming.GetRemainingStartupGraceMs(GetProcessAgeMs(taskbarWindow));
			if (startupGraceMs > 0)
			{
				_revealInProgress = true;
				Volatile.Write(ref _cooldownUntilTicks, Environment.TickCount64 + startupGraceMs);
				return;
			}
			Stopwatch stopwatch = Stopwatch.StartNew();
			List<WorkAreaReport> reports = new(rooms.Length);
			List<(NativeRect Screen, NativeRect Temporary, NativeRect Original)> changedAreas = new(rooms.Length);
			foreach (var (screen, height) in rooms)
			{
				if (GetMonitorWorkArea(screen) is not { } original)
				{
					continue;
				}
				reports.Add(new WorkAreaReport(screen, height, original));
				NativeRect temporary = original;
				temporary.Bottom = Math.Min(original.Bottom, screen.Bottom - height);
				if (!RectEquals(temporary, original))
				{
					SetWorkArea(temporary, false);
					changedAreas.Add((screen, temporary, original));
				}
			}
			double setElapsedMs = stopwatch.Elapsed.TotalMilliseconds;
			bool explorerResponded = SendWorkAreaChange(1000u);
			double responseMs = stopwatch.Elapsed.TotalMilliseconds - setElapsedMs;
			int changedDuringUpdate = 0;
			foreach (var (screen, temporary, original) in changedAreas)
			{
				if (GetMonitorWorkArea(screen) is { } current && TryRestoreBottom(current, temporary, original, out var restored))
				{
					SetWorkArea(restored, false);
					if (!RectEquals(restored, original)) changedDuringUpdate++;
					continue;
				}
				changedDuringUpdate++;
			}
			Volatile.Write(ref _lastRevealTicks, Environment.TickCount64);
			if (!explorerResponded || changedDuringUpdate > 0 || reports.Count != rooms.Length)
			{
				_reportCount++;
				long cooldownMs = _reportCount >= 3 ? 600000 : 15000;
				Volatile.Write(ref _reports, Array.Empty<WorkAreaReport>());
				Volatile.Write(ref _cooldownUntilTicks, Environment.TickCount64 + cooldownMs);
				string failureReason = !explorerResponded ? "its taskbar window did not answer"
					: changedDuringUpdate > 0 ? $"Windows worked the work area out again on {changedDuringUpdate} screen(s) meanwhile"
					: "a screen's work area could not be read";
				AppLogger.Log($"Taskbar: Explorer was not told of Start's room ({failureReason}); tried again in {cooldownMs / 1000} s");
				return;
			}
			_reportCount = 0;
			Volatile.Write(ref _reports, reports.ToArray());
			if (rooms.Length == 0)
			{
				AppLogger.Log($"Taskbar: Explorer told of the work area as it is (no bar needs room for Start now), answered in {responseMs:0.0} ms");
				return;
			}
			AppLogger.Log($"Taskbar: Explorer told of Start's room ({string.Join(", ", rooms.Select(room => room.Height + " px"))} above the bottom); the work area was short for {stopwatch.Elapsed.TotalMilliseconds:0} ms (set in {setElapsedMs:0.0} ms, Explorer answered in {responseMs:0.0} ms)");
		}
	}

	private bool SendWorkAreaChange(uint timeoutMs)
	{
		nint taskbarWindow = GetTaskbarWindow();
		return taskbarWindow != 0 && SendMessageTimeout(taskbarWindow, _wmSettingChange, _spiSetWorkArea, 0, _sendMessageAbortIfHung, timeoutMs, out _) != 0;
	}

	internal static bool TryRestoreBottom(NativeRect current, NativeRect temporary, NativeRect original, out NativeRect restored)
	{
		restored = current;
		if (current.Bottom != temporary.Bottom) return false;
		restored.Bottom = original.Bottom;
		return true;
	}

	private nint GetTaskbarWindow()
	{
		nint taskbarWindow = _taskbarWindow;
		if (taskbarWindow == 0 || !IsWindow(taskbarWindow))
		{
			taskbarWindow = TaskbarGuard.GetPrimaryTaskbarHandle();
			_taskbarWindow = taskbarWindow;
		}
		return taskbarWindow;
	}

	private static long GetProcessAgeMs(nint hwnd)
	{
		try
		{
			Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId);
			using Process process = Process.GetProcessById((int)processId);
			return (long)(DateTime.Now - process.StartTime).TotalMilliseconds;
		}
		catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is Win32Exception)
		{
			return long.MaxValue;
		}
	}

	private static long GetLastInputAgeMs()
	{
		var lastInput = new LastInputInfo
		{
			_size = (uint)Marshal.SizeOf<LastInputInfo>()
		};
		return GetLastInputInfo(ref lastInput) ? unchecked((uint)Environment.TickCount - lastInput._time) : 0u;
	}

	[DllImport("user32.dll", EntryPoint = "GetLastInputInfo")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetLastInputInfo(ref LastInputInfo info);

	private static NativeRect? GetMonitorWorkArea(NativeRect rect)
	{
		nint monitorHandle = Win32NativeApi.MonitorFromPoint(new PixelPoint
		{
			X = (rect.Left + rect.Right) / 2,
			Y = (rect.Top + rect.Bottom) / 2
		}, 2u);
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (monitorHandle == 0 || !Win32NativeApi.GetMonitorInfo(monitorHandle, ref monitorInfo))
		{
			return null;
		}
		return monitorInfo.WorkArea;
	}

	private static void SetWorkArea(NativeRect rect, bool notify)
	{
		SystemParametersInfo(47u, notify ? 1u : 0u, ref rect, 0u);
	}

	private static bool RoomsEqual(List<(NativeRect Screen, int Height)> leftRooms, List<(NativeRect Screen, int Height)> rightRooms)
	{
		if (leftRooms.Count != rightRooms.Count)
		{
			return false;
		}
		for (int index = 0; index < leftRooms.Count; index++)
		{
			if (leftRooms[index].Height != rightRooms[index].Height || !RectEquals(leftRooms[index].Screen, rightRooms[index].Screen))
			{
				return false;
			}
		}
		return true;
	}

	private static bool ReportsMatch(WorkAreaReport[] reports, List<(NativeRect Screen, int Height)> wanted)
	{
		if (reports.Length != wanted.Count)
		{
			return false;
		}
		for (int index = 0; index < reports.Length; index++)
		{
			if (reports[index].Height != wanted[index].Height || !RectEquals(reports[index].Screen, wanted[index].Screen))
			{
				return false;
			}
		}
		return true;
	}

	private static bool RectEquals(NativeRect left, NativeRect right)
	{
		if (left.Left == right.Left && left.Top == right.Top && left.Right == right.Right)
		{
			return left.Bottom == right.Bottom;
		}
		return false;
	}

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
	private static extern nint SendMessageTimeout(nint hwnd, uint message, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SystemParametersInfo(uint action, uint param, ref NativeRect rect, uint flags);

	public void Dispose()
	{
		Release();
	}
}
