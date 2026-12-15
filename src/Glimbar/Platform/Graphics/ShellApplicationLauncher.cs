using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;
using Glimbar.App;
using Glimbar.Core.Security;

namespace Glimbar.Platform.Graphics;

internal static class ShellApplicationLauncher
{
	[ComImport]
	[Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
	[InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IShellWindows
	{
		void GetCount();

		void Item();

		void GetEnumerator();

		void Register();

		void RegisterPending();

		void Revoke();

		void OnNavigate();

		void OnActivated();

		[return: MarshalAs(UnmanagedType.IDispatch)]
		object? FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object location, [MarshalAs(UnmanagedType.Struct)] ref object root, int windowClass, out int hwnd, int options);
	}

	[ComImport]
	[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IServiceProvider
	{
		void QueryService(ref Guid serviceId, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object service);
	}

	[ComImport]
	[Guid("000214E2-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellFolderView
	{
		void GetWindow();

		void ContextSensitiveHelp();

		void InsertMenusSB();

		void SetMenuSB();

		void RemoveMenusSB();

		void SetStatusTextSB();

		void EnableModelessSB();

		void TranslateAcceleratorSB();

		void BrowseObject();

		void GetViewStateStream();

		void GetControlWindow();

		void SendControlMsg();

		void QueryActiveShellView(out IShellView shellView);
	}

	[ComImport]
	[Guid("000214E3-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IShellView
	{
		void GetWindow();

		void ContextSensitiveHelp();

		void TranslateAccelerator();

		void EnableModeless();

		void UIActivate();

		void Refresh();

		void CreateViewWindow();

		void DestroyViewWindow();

		void GetCurrentInfo();

		void AddPropertySheetPages();

		void SaveViewState();

		void SelectItem();

		void GetItemObject(uint itemType, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object result);
	}

	public static event Action? ExplorerFallbackStarting;

	private const int ShellWindowClassDesktop = 8;

	private const int FindWindowNeedDispatch = 1;

	private const uint ShellViewBackground = 0u;

	private const int ShowWindowHidden = 0;

	private const int ShowWindowNormal = 1;

	private const int AllowAnyForegroundProcess = -1;

	public static void LaunchWithExplorerFallback(ProcessStartInfo startInfo)
	{
		try
		{
			Process.Start(startInfo)?.Dispose();
		}
		catch (Win32Exception exception) when (Win32LaunchErrorFilter.IsLaunchErrorCode(exception.NativeErrorCode))
		{
			AppLogger.Log($"Windows does not start {Path.GetFileName(startInfo.FileName)} for Glimbar (0x{exception.NativeErrorCode:X8}, its licence); Explorer is asked instead");
			ExplorerFallbackStarting?.Invoke();
			try
			{
				LaunchViaExplorer(startInfo);
			}
			catch (Exception explorerError) when (explorerError is COMException || explorerError is InvalidCastException || explorerError is InvalidOperationException || explorerError is ArgumentException || explorerError is RuntimeBinderException || explorerError is UnauthorizedAccessException)
			{
				AppLogger.Log("Explorer did not start it either: " + explorerError.Message);
				throw new Win32Exception(exception.NativeErrorCode, exception.Message);
			}
		}
	}

	private static void LaunchViaExplorer(ProcessStartInfo startInfo)
	{
		object? windows = null, desktop = null, browser = null, view = null, dispatch = null, application = null;
		try
		{
			var type = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), throwOnError: true)
				?? throw new InvalidOperationException("Explorer is unavailable");
			windows = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Explorer has no shell windows");
			object location = 0, root = 0;
			desktop = ((IShellWindows)windows).FindWindowSW(ref location, ref root, 8, out _, 1)
				?? throw new InvalidOperationException("Explorer has no desktop");
			var serviceId = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
			var viewId = typeof(IShellFolderView).GUID;
			((IServiceProvider)desktop).QueryService(ref serviceId, ref viewId, out browser);
			((IShellFolderView)browser).QueryActiveShellView(out var shellView);
			view = shellView;
			var dispatchId = new Guid("00020400-0000-0000-C000-000000000046");
			shellView.GetItemObject(0u, ref dispatchId, out dispatch);
			application = ((dynamic)dispatch).Application ?? throw new InvalidOperationException("Explorer has no application");
			AllowSetForegroundWindow(-1);
			((dynamic)application).ShellExecute(startInfo.FileName, startInfo.Arguments,
				startInfo.WorkingDirectory, startInfo.Verb, startInfo.WindowStyle == ProcessWindowStyle.Hidden ? 0 : 1);
		}
		finally
		{
			foreach (var instance in new[] { application, dispatch, view, browser, desktop, windows })
			{
				if (instance is not null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
			}
		}
	}

	[DllImport("user32.dll", EntryPoint = "AllowSetForegroundWindow")]
	private static extern bool AllowSetForegroundWindow(int processId);
}
