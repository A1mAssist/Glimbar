using System;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Common;
using static ManagedShell.Interop.NativeMethods;

namespace Glimbar.Shell.Taskbar;

internal sealed class TrayAppBarPositionRelay : IDisposable
{
	private readonly RenderThread _worker = new("Glimbar AppBar position relay");
	private readonly Func<nint, int, nint, nint, nint> _sendMessage;

	internal TrayAppBarPositionRelay(Func<nint, int, nint, nint, nint>? sendMessage = null)
	{
		_sendMessage = sendMessage ?? SendMessage;
	}

	internal nint Forward(APPBARMSGDATAV3 message, nint explorerWindow, uint explorerProcessId, int timeoutMs = 250)
	{
		if (explorerWindow == 0 || explorerProcessId == 0 || message.hSharedMemory <= 0 || message.dwSourceProcessId <= 0
			|| message.abd.cbSize != Marshal.SizeOf<APPBARDATAV2>()
			|| message.dwMessage is not ((int)ABMsg.ABM_QUERYPOS or (int)ABMsg.ABM_SETPOS))
		{
			return 0;
		}
		long deadlineMs = Environment.TickCount64 + Math.Max(0, timeoutMs);
		nint source = SHLockShared((nint)message.hSharedMemory, (uint)message.dwSourceProcessId);
		if (source == 0) return 0;
		try
		{
			if (Marshal.ReadInt32(source) != Marshal.SizeOf<APPBARDATAV2>()) return 0;
			APPBARDATAV2 request = Marshal.PtrToStructure<APPBARDATAV2>(source);
			// Only value copies reach the worker; a timeout must never write back to the sender later.
			message.hSharedMemory = 0;
			message.dwSourceProcessId = 0;
			if (!_worker.TryInvoke(() => ForwardCore(message, request, explorerWindow, explorerProcessId, deadlineMs),
				(int)Math.Max(0, deadlineMs - Environment.TickCount64), allowQueue: false, out var reply, out Exception? error))
			{
				if (error != null) AppLogger.Log("Taskbar: AppBar position relay: " + error.Message);
				return 0;
			}
			if (reply.Result == 0) return 0;
			Marshal.StructureToPtr(reply.Data, source, false);
			return reply.Result;
		}
		finally
		{
			SHUnlockShared(source);
		}
	}

	private (nint Result, APPBARDATAV2 Data) ForwardCore(APPBARMSGDATAV3 message, APPBARDATAV2 request, nint explorerWindow, uint explorerProcessId, long deadlineMs)
	{
		if (Environment.TickCount64 >= deadlineMs) return default;
		// Pin the process identity until its shared handle is freed, even if Explorer exits.
		nint process = OpenProcess(ProcessAccessFlags.DuplicateHandle, false, (int)explorerProcessId);
		if (process == 0) return default;
		nint shared = 0, mapped = 0, payload = 0, copyPointer = 0;
		try
		{
			shared = SHAllocShared(0, (uint)Marshal.SizeOf<APPBARDATAV2>(), explorerProcessId);
			if (shared == 0) return default;
			mapped = SHLockShared(shared, explorerProcessId);
			if (mapped == 0) return default;
			Marshal.StructureToPtr(request, mapped, false);
			SHUnlockShared(mapped);
			mapped = 0;
			message.hSharedMemory = shared;
			message.dwSourceProcessId = (int)explorerProcessId;
			payload = Marshal.AllocHGlobal(Marshal.SizeOf<APPBARMSGDATAV3>());
			Marshal.StructureToPtr(message, payload, false);
			copyPointer = Marshal.AllocHGlobal(Marshal.SizeOf<COPYDATASTRUCT>());
			Marshal.StructureToPtr(new COPYDATASTRUCT
			{
				dwData = 0, cbData = Marshal.SizeOf<APPBARMSGDATAV3>(), lpData = payload
			}, copyPointer, false);

			// SendMessageTimeout cannot report when a timed-out receiver stops using the shared handle.
			// One isolated in-flight send owns all buffers until SendMessage really returns.
			// shortcut: a permanently hung Explorer retains this one send until Glimbar exits; replace with a helper process if cancellation is needed.
			if (Environment.TickCount64 >= deadlineMs) return default;
			nint result = _sendMessage(explorerWindow, 0x004A, (nint)message.abd.hWnd, copyPointer);
			if (result == 0) return default;
			mapped = SHLockShared(shared, explorerProcessId);
			if (mapped == 0) return default;
			APPBARDATAV2 response = Marshal.PtrToStructure<APPBARDATAV2>(mapped);
			return response.cbSize == Marshal.SizeOf<APPBARDATAV2>() ? (result, response) : default;
		}
		finally
		{
			if (mapped != 0) SHUnlockShared(mapped);
			if (copyPointer != 0) Marshal.FreeHGlobal(copyPointer);
			if (payload != 0) Marshal.FreeHGlobal(payload);
			if (shared != 0) SHFreeShared(shared, explorerProcessId);
			CloseHandle(process);
		}
	}

	public void Dispose() => _worker.Dispose();
}
