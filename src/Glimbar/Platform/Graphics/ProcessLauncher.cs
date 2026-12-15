using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Graphics;

internal static class ProcessLauncher
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	public struct StartupInfo
	{
		public int Size;

		public string? Reserved;

		public string? Desktop;

		public string? Title;

		public int X;

		public int Y;

		public int Width;

		public int Height;

		public int ConsoleBufferColumns;

		public int ConsoleBufferRows;

		public int FillAttribute;

		public int Flags;

		public short ShowWindow;

		public short ReservedBytesLength;

		public nint ReservedBytes;

		public nint StandardInput;

		public nint StandardOutput;

		public nint StandardError;
	}

	private struct StartupInfoEx
	{
		public StartupInfo StartupInfo;

		public nint AttributeList;
	}

	private struct ProcessInformation
	{
		public nint ProcessHandle;

		public nint ThreadHandle;

		public int ProcessId;

		public int ThreadId;
	}

	private const int AppModelErrorNoPackage = 15700;

	public static bool IsPackaged { get; } = HasPackageIdentity();

	private const uint CreateNoWindow = 134217728u;

	private const uint ExtendedStartupInfoPresent = 524288u;

	private const nint ProcThreadAttributeDesktopAppPolicy = 131090;

	private const int DesktopAppBreakawayEnableProcessTree = 1;

	public static int StartHelperProcess(string arguments)
	{
		string executablePath = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
		nint attributeList = 0;
		nint attributeValue = 0;
		try
		{
			nint attributeListSize = 0;
			InitializeProcThreadAttributeList(0, 1, 0, ref attributeListSize);
			attributeList = Marshal.AllocHGlobal(attributeListSize);
			if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref attributeListSize))
			{
				Marshal.FreeHGlobal(attributeList);
				attributeList = 0;
				throw new Win32Exception(Marshal.GetLastWin32Error());
			}
			attributeValue = Marshal.AllocHGlobal(4);
			Marshal.WriteInt32(attributeValue, 1);
			if (!UpdateProcThreadAttribute(attributeList, 0u, 131090, attributeValue, 4, 0, 0))
			{
				throw new Win32Exception(Marshal.GetLastWin32Error());
			}
			StartupInfoEx startupInfo = new StartupInfoEx
			{
				AttributeList = attributeList
			};
			startupInfo.StartupInfo.Size = Marshal.SizeOf<StartupInfoEx>();
			if (!CreateProcessW(null, "\"" + executablePath + "\" " + arguments, 0, 0, false, 134742016u, 0, Path.GetDirectoryName(executablePath), ref startupInfo, out var processInfo))
			{
				throw new Win32Exception(Marshal.GetLastWin32Error());
			}
			CloseHandle(processInfo.ThreadHandle);
			CloseHandle(processInfo.ProcessHandle);
			return processInfo.ProcessId;
		}
		finally
		{
			if (attributeList != 0)
			{
				DeleteProcThreadAttributeList(attributeList);
				Marshal.FreeHGlobal(attributeList);
			}
			if (attributeValue != 0)
			{
				Marshal.FreeHGlobal(attributeValue);
			}
		}
	}

	private static bool HasPackageIdentity()
	{
		try
		{
			int nameLength = 0;
			return GetCurrentPackageFullName(ref nameLength, null) != 15700;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW", SetLastError = true)]
	private static extern bool CreateProcessW(string? applicationName, string commandLine, nint processAttributes, nint threadAttributes, bool inheritHandles, uint creationFlags, nint environment, string? currentDirectory, ref StartupInfoEx startupInfo, out ProcessInformation processInformation);

	[DllImport("kernel32.dll", EntryPoint = "InitializeProcThreadAttributeList", SetLastError = true)]
	private static extern bool InitializeProcThreadAttributeList(nint attributeList, int attributeCount, int flags, ref nint size);

	[DllImport("kernel32.dll", EntryPoint = "UpdateProcThreadAttribute", SetLastError = true)]
	private static extern bool UpdateProcThreadAttribute(nint attributeList, uint attribute, nint value, nint valueSize, nint previousValue, nint returnSize, nint reserved);

	[DllImport("kernel32.dll", EntryPoint = "DeleteProcThreadAttributeList")]
	private static extern void DeleteProcThreadAttributeList(nint attributeList);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetCurrentPackageFullName")]
	private static extern int GetCurrentPackageFullName(ref int length, char[]? packageFullName);
}
