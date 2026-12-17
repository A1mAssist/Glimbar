using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal enum StartMenuOpenRoute
{
	GlimbarOverlay,
	NativePerMonitor,
	WindowsKeyFallback,
	Windows10Fallback
}

internal static class StartMenuController
{
	[ComImport]
	[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IComServiceProvider
	{
		[PreserveSig]
		int QueryService(
			ref Guid serviceId,
			ref Guid interfaceId,
			[MarshalAs(UnmanagedType.IUnknown)] out object? service);
	}

	[ComImport]
	[Guid("4D4C1E64-E410-4FAA-BAFA-59CA069BFEC2")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IImmersiveShellService
	{
		[PreserveSig]
		int GetCount(out uint count);

		[PreserveSig]
		int GetConnectedCount(out uint count);

		[PreserveSig]
		int GetAt(uint index, [MarshalAs(UnmanagedType.IUnknown)] out object? monitor);

		[PreserveSig]
		int GetFromHandle(nint monitorHandle, [MarshalAs(UnmanagedType.IUnknown)] out object? monitor);
	}

	[ComImport]
	[Guid("D8D60399-A0F1-F987-5551-321FD1B49864")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IStartMenuView
	{
		[PreserveSig]
		int ShowStartView(int activationReason, int flags);

		[PreserveSig]
		int Dismiss();

		[PreserveSig]
		int DismissWithTransition();

		[PreserveSig]
		int DismissSynchronouslyWithoutTransition();

		[PreserveSig]
		int IsVisible(out int isVisible);

		[PreserveSig]
		int OnStartButtonPressed();

		[PreserveSig]
		int SetForeground();

		[PreserveSig]
		int ConnectToMonitor([MarshalAs(UnmanagedType.IUnknown)] object monitor);
	}

	private const int StartViewActivationReason = 11;
	private const uint ClassActivationContext = 1028;
	private const uint MonitorDefaultToNearest = 2;
	private const int StartViewFlags = 0;
	private const int Windows11Build = 22000;
	private const int Windows10TestBuild = 19045;
	public const string CommandLineName = "--start-menu-check";
	internal const string Windows10TestEnvironment = "GLIMBAR_TEST_WINDOWS10_START";
	internal const string Windows10FallbackMessage =
		"Win10: Windows Start opens on the primary monitor; Glimbar Start is recommended for per-monitor placement";

	internal static int WindowsBuild { get; } =
		Environment.GetEnvironmentVariable(Windows10TestEnvironment) == "1"
			? Windows10TestBuild
			: Environment.OSVersion.Version.Build;

	internal static bool IsWindows10StartMenuFallback => IsWindows10Build(WindowsBuild);

	internal static bool IsWindows10Build(int windowsBuild) => windowsBuild < Windows11Build;

	internal static StartMenuOpenRoute PlanStartMenuOpen(
		bool ownStart,
		bool hasPrimaryOverlay,
		int secondaryTaskbarCount,
		nint monitorHandle,
		int windowsBuild)
	{
		if (ownStart && hasPrimaryOverlay)
		{
			return StartMenuOpenRoute.GlimbarOverlay;
		}

		if (IsWindows10Build(windowsBuild))
		{
			return StartMenuOpenRoute.Windows10Fallback;
		}

		return secondaryTaskbarCount == 0 || monitorHandle == 0
			? StartMenuOpenRoute.WindowsKeyFallback
			: StartMenuOpenRoute.NativePerMonitor;
	}

	internal static void OpenWindows10Fallback(bool ownStart, Action<ushort> sendKey, Action<string> log)
	{
		if (!ownStart)
		{
			log(Windows10FallbackMessage);
		}
		sendKey(91);
	}

	private static readonly Guid ImmersiveShellClassId =
		new("C2F03A33-21F5-47FA-B4BB-156362A2F239");

	private static readonly Guid ImmersiveShellServiceId =
		new("47094E3A-0CF2-430F-806F-CF9E4F0F12DD");

	private static readonly Guid StartMenuViewServiceId =
		new("6F86E01C-C649-4D61-BE23-F1322DDECA9D");

	public static bool TryShowStartMenuOnMonitor(nint monitorHandle)
	{
		if (monitorHandle == 0 || IsWindows10StartMenuFallback)
		{
			return false;
		}

		object? shellObject = null;
		object? monitorServiceObject = null;
		object? monitorObject = null;
		object? startMenuObject = null;

		try
		{
			Guid classId = ImmersiveShellClassId;
			Guid serviceProviderInterfaceId = typeof(IComServiceProvider).GUID;
			int result = CoCreateInstance(
				ref classId,
				0,
				ClassActivationContext,
				ref serviceProviderInterfaceId,
				out shellObject);

			if (result < 0 || shellObject is not IComServiceProvider serviceProvider)
			{
				return LogStartMenuFailure("the immersive shell", result);
			}

			Guid monitorServiceId = ImmersiveShellServiceId;
			Guid monitorServiceInterfaceId = typeof(IImmersiveShellService).GUID;
			result = serviceProvider.QueryService(
				ref monitorServiceId,
				ref monitorServiceInterfaceId,
				out monitorServiceObject);

			if (result < 0 || monitorServiceObject is not IImmersiveShellService monitorService)
			{
				return LogStartMenuFailure("the monitor service", result);
			}

			result = monitorService.GetFromHandle(monitorHandle, out monitorObject);
			if (result < 0 || monitorObject is null)
			{
				return LogStartMenuFailure("the screen", result);
			}

			Guid startMenuServiceId = StartMenuViewServiceId;
			Guid startMenuInterfaceId = typeof(IStartMenuView).GUID;
			result = serviceProvider.QueryService(
				ref startMenuServiceId,
				ref startMenuInterfaceId,
				out startMenuObject);

			if (result < 0 || startMenuObject is not IStartMenuView startMenuView)
			{
				return LogStartMenuFailure("the launcher", result);
			}

			if (startMenuView.IsVisible(out int isVisible) >= 0 && isVisible != 0)
			{
				return true;
			}

			result = startMenuView.ConnectToMonitor(monitorObject);
			if (result < 0)
			{
				return LogStartMenuFailure("moving Start", result);
			}

			result = startMenuView.ShowStartView(StartViewActivationReason, StartViewFlags);
			return result >= 0 || LogStartMenuFailure("showing Start", result);
		}
		catch (Exception exception) when (
			exception is COMException ||
			exception is InvalidCastException ||
			exception is InvalidComObjectException)
		{
			AppLogger.Log(
				"Taskbar: Start on this screen failed (" + exception.Message + "); the Windows key opens it");
			return false;
		}
		finally
		{
			ReleaseComObjects(startMenuObject, monitorObject, monitorServiceObject, shellObject);
		}
	}

	public static bool TryDismissStartMenu()
	{
		if (IsWindows10StartMenuFallback)
		{
			return false;
		}

		object? shellObject = null;
		object? startMenuObject = null;

		try
		{
			Guid classId = ImmersiveShellClassId;
			Guid serviceProviderInterfaceId = typeof(IComServiceProvider).GUID;
			if (CoCreateInstance(
					ref classId,
					0,
					ClassActivationContext,
					ref serviceProviderInterfaceId,
					out shellObject) < 0 ||
				shellObject is not IComServiceProvider serviceProvider)
			{
				return false;
			}

			Guid serviceId = StartMenuViewServiceId;
			Guid interfaceId = typeof(IStartMenuView).GUID;
			if (serviceProvider.QueryService(ref serviceId, ref interfaceId, out startMenuObject) < 0 ||
				startMenuObject is not IStartMenuView startMenuView)
			{
				return false;
			}

			return startMenuView.Dismiss() >= 0;
		}
		catch (Exception exception) when (
			exception is COMException ||
			exception is InvalidCastException ||
			exception is InvalidComObjectException)
		{
			return false;
		}
		finally
		{
			ReleaseComObjects(startMenuObject, shellObject);
		}
	}

	public static int RunStartMenuCheck(string[] arguments)
	{
		if (arguments.Length < 4)
		{
			return 2;
		}

		List<string> results = new();
		try
		{
			int x = int.Parse(arguments[1], CultureInfo.InvariantCulture);
			int y = int.Parse(arguments[2], CultureInfo.InvariantCulture);
			nint monitorHandle = MonitorFromPoint(
				new PixelPoint { X = x, Y = y },
				MonitorDefaultToNearest);

			results.Add($"screen at {x},{y}: 0x{monitorHandle:X}");
			results.Add("opened: " + TryShowStartMenuOnMonitor(monitorHandle));

			Thread.Sleep(1500);

			nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
			Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect bounds);
			Win32NativeApi.GetWindowThreadProcessId(foregroundWindow, out uint processId);

			string foregroundProcessName;
			try
			{
				using Process process = Process.GetProcessById((int)processId);
				foregroundProcessName = process.ProcessName;
			}
			catch (ArgumentException)
			{
				foregroundProcessName = "?";
			}

			nint foregroundMonitor = Win32NativeApi.MonitorFromWindow(
				foregroundWindow,
				MonitorDefaultToNearest);
			results.Add(
				$"front: {foregroundProcessName} 0x{foregroundWindow:X} at " +
				$"{bounds.Left},{bounds.Top}-{bounds.Right},{bounds.Bottom}, on the asked screen: " +
				(foregroundMonitor == monitorHandle));
			results.Add("closed: " + TryDismissStartMenu());
		}
		catch (Exception exception)
		{
			results.Add("failed: " + exception);
		}

		File.WriteAllLines(arguments[3], results);
		return 0;
	}

	private static bool LogStartMenuFailure(string stage, int hresult)
	{
		AppLogger.Log(
			$"Taskbar: Start on this screen failed at {stage} (0x{hresult:X8}); the Windows key opens it");
		return false;
	}

	private static void ReleaseComObjects(params object?[] comObjects)
	{
		foreach (object? comObject in comObjects)
		{
			if (comObject is not null && Marshal.IsComObject(comObject))
			{
				Marshal.ReleaseComObject(comObject);
			}
		}
	}

	[DllImport("user32.dll", EntryPoint = "MonitorFromPoint")]
	private static extern nint MonitorFromPoint(PixelPoint point, uint flags);

	[DllImport("ole32.dll", EntryPoint = "CoCreateInstance")]
	private static extern int CoCreateInstance(
		ref Guid classId,
		nint outer,
		uint classContext,
		ref Guid interfaceId,
		[MarshalAs(UnmanagedType.IUnknown)] out object? instance);
}
