using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Services.Integrations;

internal static partial class CrashDumpWriter
{
	private const int DumpsToKeep = 3;
	private const int DumpTimeoutMs = 20000;
	private const uint DumpType = 4196u;
	private const uint CreateNoWindow = 134217728u;
	private const uint DumpProcessAccess = 1104u;

	public const string WriteDumpSwitch = "--write-dump";

	private static nint _previousFilter;

	private static int _handlingCrash;

	private static string? _processPath;

	public static string CrashDirectory => Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "crashes");

	public unsafe static void InstallNativeCrashHandler()
	{
		try
		{
			_processPath = Environment.ProcessPath;
			_previousFilter = SetUnhandledExceptionFilter((nint)(delegate* unmanaged<ExceptionPointers*, int>)(&HandleNativeCrash));
		}
		catch (Exception exception)
		{
			AppLogger.Log("Crash capture: not installed: " + exception.Message);
		}
	}

	[UnmanagedCallersOnly]
	private unsafe static int HandleNativeCrash(ExceptionPointers* exception)
	{
		if (Interlocked.Exchange(ref _handlingCrash, 1) == 0)
		{
			TryRecordNativeCrash(exception);
		}
		if (_previousFilter == 0)
		{
			return 0;
		}
		return ((delegate* unmanaged<ExceptionPointers*, int>)_previousFilter)(exception);
	}

	private unsafe static void TryRecordNativeCrash(ExceptionPointers* exception)
	{
		try
		{
			ThreadContext* context = exception->ExceptionRecord;
			AppLogger.Log($"Fatal (native): {FormatExitCode((int)context->ExceptionCode)} at {FormatFaultAddress(context->ExceptionAddress)}, thread {GetCurrentThreadId()}");
			TryRestoreTaskbar();
			string? path = TryWriteDump(exception);
			AppLogger.Log("Fatal (native): " + (path is null ? "no crash dump could be written" : "crash dump " + path));
		}
		catch
		{
			// Always give the previous native exception filter control, even if logging fails.
			return;
		}
	}

	private static void TryRestoreTaskbar()
	{
		try
		{
			TaskbarGuard.RestoreSavedTaskbarState("as Glimbar crashed");
		}
		catch
		{
			// A taskbar restore failure must not prevent writing the crash dump.
			return;
		}
	}

	private unsafe static string FormatFaultAddress(nint address)
	{
		if (!GetModuleHandleExW(6u, address, out var module) || module == 0)
		{
			return $"0x{address:X}";
		}
		char* pathBuffer = stackalloc char[260];
		uint pathLength = GetModuleFileNameW(module, pathBuffer, 260u);
		string moduleName = ((pathLength == 0) ? "?" : Path.GetFileName(new string(pathBuffer, 0, (int)pathLength)));
		return $"{moduleName}+0x{address - module:X}";
	}

	private unsafe static string? TryWriteDump(ExceptionPointers* exception)
	{
		if (_processPath == null)
		{
			return null;
		}
		try
		{
			Directory.CreateDirectory(CrashDirectory);
			foreach (FileInfo item in (from fileInfo in new DirectoryInfo(CrashDirectory).GetFiles("*.dmp")
									   orderby fileInfo.CreationTimeUtc descending
									   select fileInfo).Skip(DumpsToKeep - 1))
			{
				item.Delete();
			}
			string path = CrashDirectory;
			string dumpPath = Path.Combine(path, $"Glimbar-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
			char[] commandLine = $"\"{_processPath}\" {WriteDumpSwitch} {Environment.ProcessId} {GetCurrentThreadId()} {(long)exception} \"{dumpPath}\"\0".ToCharArray();
			StartupInfo startupInfo = new StartupInfo
			{
				Size = sizeof(StartupInfo)
			};
			if (!CreateProcessW(null, commandLine, 0, 0, false, CreateNoWindow, 0, null, ref startupInfo, out var dumpProcess))
			{
				return null;
			}
			try
			{
				if (WaitForSingleObject(dumpProcess.ProcessHandle, DumpTimeoutMs) != 0)
				{
					return null;
				}
				uint exitCode;
				return (GetExitCodeProcess(dumpProcess.ProcessHandle, out exitCode) && exitCode == 0 && File.Exists(dumpPath)) ? dumpPath : null;
			}
			finally
			{
				CloseHandle(dumpProcess.ThreadHandle);
				CloseHandle(dumpProcess.ProcessHandle);
			}
		}
		catch (Exception)
		{
			return null;
		}
	}

	public unsafe static int WriteDumpCommand(string[] args)
	{
		if (!int.TryParse(args[1], out var processId) || !uint.TryParse(args[2], out var threadId) || !long.TryParse(args[3], out var exceptionAddress))
		{
			return 2;
		}
		string path = args[4];
		nint processHandle = OpenProcess(DumpProcessAccess, false, processId);
		if (processHandle == 0)
		{
			return 3;
		}
		bool written = false;
		try
		{
			using (FileStream dumpStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
			{
				MinidumpExceptionInformation exceptionInfo = new MinidumpExceptionInformation
				{
					ThreadId = threadId,
					ExceptionPointers = (ExceptionPointers*)exceptionAddress,
					ClientPointers = 1
				};
				written = MiniDumpWriteDump(processHandle, (uint)processId, dumpStream.SafeFileHandle, DumpType, (exceptionAddress != 0L) ? (&exceptionInfo) : null, 0, 0);
			}
			return written ? 0 : 4;
		}
		catch (Exception)
		{
			return 5;
		}
		finally
		{
			CloseHandle(processHandle);
			if (!written)
			{
				TryDeleteIncompleteDump(path);
			}
		}
	}

	private static void TryDeleteIncompleteDump(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception)
		{
			// Preserve the dump writer's original exit code.
			return;
		}
	}

	public unsafe static void ScheduleNativeCrashTest()
	{
		string? testMode = Environment.GetEnvironmentVariable("GLIMBAR_TEST_NATIVE_CRASH");
		if (testMode is not ("1" or "managed"))
		{
			return;
		}
		AppLogger.Log("Crash capture: test crash in 10 s (GLIMBAR_TEST_NATIVE_CRASH=" + testMode + ")");
		Task.Delay(TimeSpan.FromSeconds(10L)).ContinueWith(delegate
		{
			if (NativeLibrary.TryLoad("msvcrt.dll", out var handle) && NativeLibrary.TryGetExport(handle, "strlen", out var address))
			{
				if (testMode == "managed")
				{
					((delegate* unmanaged<nint, nint>)address)(16);
				}
				else
				{
					CreateThread(0, 0u, address, 16, 0u, out var _);
				}
			}
		}, TaskScheduler.Default);
	}

	public static string FormatExitCode(int exitCode)
	{
		string code = $"0x{(uint)exitCode:X8}";
		string description = ((uint)exitCode) switch
		{
			0u => "a normal exit",
			1u => "ended by another program (End task, or a kill with code 1)",
			uint.MaxValue => "ended by another program (a kill with code -1, as PowerShell's Stop-Process does)",
			3221225477u => "access violation: code read or wrote memory it may not",
			3221226505u => "fail-fast: a Windows or .NET check stopped the process (also stack buffer overrun); other programs' code inside Glimbar is listed earlier in the log",
			3221226356u => "heap corruption",
			3221225725u => "stack overflow",
			3221226525u => "a fault inside a callback from Windows",
			3221227010u => "fail-fast raised by a component",
			3762504530u => "a .NET exception nobody caught",
			2148734499u => ".NET fail-fast (Environment.FailFast)",
			2148734214u => ".NET runtime internal error",
			3221225786u => "Ctrl+C or the console closing",
			1073807364u => "ended by Windows (log off or shut down)",
			_ => "unknown",
		};
		return code + " (" + description + ")";
	}
}
