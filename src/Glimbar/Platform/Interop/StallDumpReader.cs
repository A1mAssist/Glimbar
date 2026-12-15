using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Interop;

internal static class StallDumpReader
{
	private const int MaxFrames = 64;

	private const int ContextSize = 1232;

	private const int FrameSize = 512;

	private const uint ContextFlags = 1048587u;

	private const int ContextFlagsOffset = 48;

	private const int StackPointerOffset = 152;

	private const int FramePointerOffset = 160;

	private const int InstructionPointerOffset = 248;

	private const int FramePcOffset = 0;

	private const int FrameBaseOffset = 32;

	private const int FrameStackOffset = 48;

	private const int FlatAddressMode = 3;

	private const uint Amd64Machine = 34404u;

	private const uint ProcessReadAccess = 1040u;

	private const uint ThreadContextAccess = 74u;

	private const uint DeferredLoads = 4u;

	private const uint NoPrompts = 524288u;

	private const uint FailCriticalErrors = 512u;

	private const int SymbolInfoSize = 88;

	private const int MaxSymbolNameLength = 200;

	private const string OtherWindows = "other windows";

	private static readonly nint MessageOnlyWindows = -3;

	private static int _resolutionCount;

	private static long _lastResolutionAt;

	public static string GetStallEventName(int processId)
	{
		return $"Local\\Glimbar.Stalled.{processId}";
	}

	public static void LogStalledThreads(Process process)
	{
		long tickCount = Environment.TickCount64;
		if (!WpfStallResolver.ShouldResolve(_resolutionCount, tickCount - _lastResolutionAt))
		{
			return;
		}
		_resolutionCount++;
		_lastResolutionAt = tickCount;
		if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
		{
			return;
		}
		nint processHandle = OpenProcess(ProcessReadAccess, false, process.Id);
		if (processHandle == 0)
		{
			AppLogger.Log($"Stall: Glimbar could not be looked at ({Marshal.GetLastWin32Error()})");
			return;
		}
		try
		{
			SymSetOptions(DeferredLoads | FailCriticalErrors | NoPrompts);
			if (!SymInitializeW(processHandle, Environment.SystemDirectory, true))
			{
				AppLogger.Log($"Stall: no names for Glimbar's programs ({Marshal.GetLastWin32Error()})");
				return;
			}
			try
			{
				Dictionary<uint, string> threadWindows = CollectThreadWindows((uint)process.Id);
				process.Refresh();
				foreach (ProcessThread thread in process.Threads)
				{
					List<string> frames = ReadThreadFrames(processHandle, (uint)thread.Id);
					if (threadWindows.TryGetValue((uint)thread.Id, out var windowLabel))
					{
						AppLogger.Log(WpfStallResolver.FormatRecentFrames(windowLabel, frames));
						continue;
					}
					string? stallKind = WpfStallResolver.DetectStallKind(frames);
					if (stallKind != null)
					{
						AppLogger.Log(WpfStallResolver.FormatRecentFrames(stallKind, frames));
					}
				}
			}
			finally
			{
				SymCleanup(processHandle);
			}
		}
		finally
		{
			CloseHandle(processHandle);
		}
		AppLogger.Log($"Stall: looked at in {Environment.TickCount64 - tickCount} ms");
	}

	private static Dictionary<uint, string> CollectThreadWindows(uint processId)
	{
		var labels = new Dictionary<uint, string>();
		void CollectWindow(nint window)
		{
			uint threadId = Win32NativeApi.GetWindowThreadProcessId(window, out uint ownerId);
			if (threadId == 0 || ownerId != processId)
				return;

			var buffer = new char[64];
			int length = Math.Max(0, Win32NativeApi.GetClassName(window, buffer, buffer.Length));
			labels.TryGetValue(threadId, out string? current);
			labels[threadId] = MergeWindowLabel(current, new string(buffer, 0, length));
		}

		Win32NativeApi.EnumWindows((window, _) =>
		{
			CollectWindow(window);
			return true;
		}, 0);
		for (nint window = FindWindowExW(MessageOnlyWindows, 0, null, null); window != 0;
			window = FindWindowExW(MessageOnlyWindows, window, null, null))
			CollectWindow(window);
		return labels;
	}

	internal static string MergeWindowLabel(string? current, string windowClass)
	{
		string? label = windowClass switch
		{
			"Glimbar.Overlay" => "the island and the bar",
			"Shell_TrayWnd" => "the tray",
			_ when windowClass.StartsWith("HwndWrapper", StringComparison.Ordinal) => "Start, Settings, pop-ups or widgets",
			_ => null
		};
		if (label is null)
			return current ?? OtherWindows;
		if (current is null or OtherWindows)
			return label;
		return current.Contains(label, StringComparison.Ordinal) ? current : current + " + " + label;
	}

	private unsafe static List<string> ReadThreadFrames(nint processHandle, uint threadId)
	{
		List<string> frames = new List<string>();
		nint threadHandle = OpenThread(ThreadContextAccess, false, threadId);
		if (threadHandle == 0)
		{
			return frames;
		}
		byte* threadContext = (byte*)NativeMemory.AlignedAlloc(ContextSize, 16u);
		byte* stackFrame = stackalloc byte[FrameSize];
		try
		{
			new Span<byte>(threadContext, ContextSize).Clear();
			new Span<byte>(stackFrame, FrameSize).Clear();
			*(uint*)(threadContext + ContextFlagsOffset) = ContextFlags;
			if (SuspendThread(threadHandle) == uint.MaxValue)
			{
				return frames;
			}
			try
			{
				if (!GetThreadContext(threadHandle, threadContext))
				{
					return frames;
				}
				SetFrameAddress(stackFrame + FramePcOffset, *(ulong*)(threadContext + InstructionPointerOffset));
				SetFrameAddress(stackFrame + FrameBaseOffset, *(ulong*)(threadContext + FramePointerOffset));
				SetFrameAddress(stackFrame + FrameStackOffset, *(ulong*)(threadContext + StackPointerOffset));
				nint dbgHelp = NativeLibrary.Load("dbghelp.dll");
				nint functionTableAccess = NativeLibrary.GetExport(dbgHelp, "SymFunctionTableAccess64");
				nint getModuleBase = NativeLibrary.GetExport(dbgHelp, "SymGetModuleBase64");
				while (frames.Count < MaxFrames && StackWalk64(Amd64Machine, processHandle, threadHandle, stackFrame, threadContext, 0, functionTableAccess, getModuleBase, 0))
				{
					ulong instructionPointer = *(ulong*)stackFrame;
					if (instructionPointer == 0L)
					{
						break;
					}
					frames.Add(ResolveSymbol(processHandle, instructionPointer));
				}
			}
			finally
			{
				ResumeThread(threadHandle);
			}
		}
		finally
		{
			NativeMemory.AlignedFree(threadContext);
			CloseHandle(threadHandle);
		}
		return frames;
	}

	private unsafe static void SetFrameAddress(byte* frameAddress, ulong offset)
	{
		*(ulong*)frameAddress = offset;
		((int*)frameAddress)[3] = FlatAddressMode;
	}

	private unsafe static string ResolveSymbol(nint processHandle, ulong address)
	{
		ulong moduleBase = SymGetModuleBase64(processHandle, address);
		if (moduleBase == 0L)
		{
			return WpfStallResolver.FormatFunction("", null, address);
		}
		StringBuilder modulePath = new StringBuilder(520);
		string moduleName = ((K32GetModuleFileNameExW(processHandle, (nint)moduleBase, modulePath, modulePath.Capacity) != 0) ? Path.GetFileNameWithoutExtension(modulePath.ToString()) : "?");
		byte* symbolInfo = stackalloc byte[490];
		new Span<byte>(symbolInfo, 490).Clear();
		*(int*)symbolInfo = SymbolInfoSize;
		((int*)symbolInfo)[20] = MaxSymbolNameLength;
		string? function = null;
		if (SymFromAddrW(processHandle, address, out var displacement, symbolInfo) && displacement < 1024)
		{
			function = new string((char*)symbolInfo + 42);
		}
		return WpfStallResolver.FormatFunction(moduleName, function, address - moduleBase);
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
	private static extern nint FindWindowExW(nint parentHwnd, nint childAfter, string? className, string? windowName);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

	[DllImport("kernel32.dll", EntryPoint = "OpenThread", SetLastError = true)]
	private static extern nint OpenThread(uint desiredAccess, bool inheritHandle, uint threadId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "SuspendThread")]
	private static extern uint SuspendThread(nint thread);

	[DllImport("kernel32.dll", EntryPoint = "ResumeThread")]
	private static extern uint ResumeThread(nint thread);

	[DllImport("kernel32.dll", EntryPoint = "GetThreadContext", SetLastError = true)]
	private unsafe static extern bool GetThreadContext(nint threadHandle, byte* context);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "K32GetModuleFileNameExW")]
	private static extern uint K32GetModuleFileNameExW(nint process, nint module, StringBuilder fileName, int size);

	[DllImport("dbghelp.dll", EntryPoint = "SymSetOptions")]
	private static extern uint SymSetOptions(uint options);

	[DllImport("dbghelp.dll", CharSet = CharSet.Unicode, EntryPoint = "SymInitializeW", SetLastError = true)]
	private static extern bool SymInitializeW(nint process, string? userSearchPath, bool invadeProcess);

	[DllImport("dbghelp.dll", EntryPoint = "SymCleanup")]
	private static extern bool SymCleanup(nint process);

	[DllImport("dbghelp.dll", EntryPoint = "SymGetModuleBase64")]
	private static extern ulong SymGetModuleBase64(nint process, ulong address);

	[DllImport("dbghelp.dll", CharSet = CharSet.Unicode, EntryPoint = "SymFromAddrW")]
	private unsafe static extern bool SymFromAddrW(nint process, ulong address, out ulong displacement, byte* symbolInfo);

	[DllImport("dbghelp.dll", EntryPoint = "StackWalk64")]
	private unsafe static extern bool StackWalk64(uint machineType, nint process, nint thread, byte* frame, byte* context, nint readMemory, nint functionTableAccess, nint getModuleBase, nint translateAddress);
}
