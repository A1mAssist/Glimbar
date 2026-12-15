using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Glimbar.Services.Integrations;

internal static partial class CrashDumpWriter
{
	public struct ThreadContext
	{
		public ThreadContext() { }

		public uint ExceptionCode = default;

		public uint ExceptionFlags = default;

		public unsafe ThreadContext* NestedExceptionRecord = default;

		public nint ExceptionAddress = default;

		public uint ParameterCount = default;

		public unsafe fixed ulong ExceptionInformation[15];
	}

	public struct ExceptionPointers
	{
		public ExceptionPointers() { }

		public unsafe ThreadContext* ExceptionRecord = default;

		public nint ContextRecord = default;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct MinidumpExceptionInformation
	{
		public uint ThreadId;

		public unsafe ExceptionPointers* ExceptionPointers;

		public int ClientPointers;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct StartupInfo
	{
		public int Size;

		public nint Reserved;

		public nint Desktop;

		public nint Title;

		public int X;

		public int Y;

		public int Width;

		public int Height;

		public int ConsoleBufferWidthChars;

		public int ConsoleBufferHeightChars;

		public int FillAttribute;

		public int Flags;

		public short ShowWindow;

		public short ReservedDataSize;

		public nint ReservedData;

		public nint StandardInput;

		public nint StandardOutput;

		public nint StandardError;
	}

	private struct ProcessInformation
	{
		public nint ProcessHandle;

		public nint ThreadHandle;

		public uint ProcessId;

		public uint ThreadId;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW", SetLastError = true)]
	private static extern bool CreateProcessW(string? applicationName, char[] commandLine, nint processAttributes, nint threadAttributes, bool inheritHandles, uint creationFlags, nint environment, string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
	private static extern uint WaitForSingleObject(nint handle, int timeoutMs);

	[DllImport("kernel32.dll", EntryPoint = "GetExitCodeProcess")]
	private static extern bool GetExitCodeProcess(nint process, out uint exitCode);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
	private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

	[DllImport("dbghelp.dll", EntryPoint = "MiniDumpWriteDump", SetLastError = true)]
	private unsafe static extern bool MiniDumpWriteDump(nint process, uint processId, SafeFileHandle file, uint dumpType, MinidumpExceptionInformation* exceptionInfo, nint userStreamInfo, nint callbackInfo);

	[DllImport("kernel32.dll", EntryPoint = "SetUnhandledExceptionFilter")]
	private static extern nint SetUnhandledExceptionFilter(nint filter);

	[DllImport("kernel32.dll", EntryPoint = "CreateThread")]
	private static extern nint CreateThread(nint threadAttributes, nuint stackSize, nint startAddress, nint parameter, uint creationFlags, out uint threadId);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	private static extern uint GetCurrentThreadId();

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleExW")]
	private static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleFileNameW")]
	private unsafe static extern uint GetModuleFileNameW(nint module, char* fileName, uint capacity);
}
