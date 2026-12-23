using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Microsoft.Win32;
using WinRT;

namespace Glimbar.Platform.Windows;

internal sealed record OverviewDesktop(Guid Id, string Name, bool IsCurrent);

internal sealed class OverviewDesktopService : IDisposable
{
	private static readonly Guid DesktopManagerService = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
	private readonly bool _canManage;
	private IVirtualDesktopManager? _filter;
	private IVirtualDesktopManagerInternal? _manager;
	private IApplicationViewCollection? _views;
	private nint _shellWindow;
	private long _retryFilterAt;
	private long _retryManagerAt;
	private bool _disposed;

	public OverviewDesktopService()
	{
		if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64)
			return;

		Version version = Environment.OSVersion.Version;
		if (version.Major != 10 || version.Minor != 0)
			return;
		try
		{
			int revision = version.Build == 26100
				? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null) as int? ?? 0
				: 0;
			_canManage = SupportsManagement(version.Build, revision);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"Task view: cannot determine the shell revision (0x{exception.HResult:X8}).");
		}
	}

	// The shell's private interfaces have changed even between updates of the same Windows release.
	internal static bool SupportsManagement(int build, int revision) =>
		build is 26200 or 26300 || (build == 26100 && revision >= 2605);

	public IReadOnlyList<OverviewDesktop> List() => WithManager<IReadOnlyList<OverviewDesktop>>(manager =>
	{
		using var current = Hold(manager.GetCurrentDesktop());
		Guid currentId = current.Value.GetId();
		using var items = Hold(manager.GetDesktops());
		OverviewDesktop[] desktops = new OverviewDesktop[items.Value.GetCount()];
		bool foundCurrent = false;
		for (int i = 0; i < desktops.Length; i++)
		{
			using var desktop = Hold(items.Value.GetAt(i, typeof(IVirtualDesktop).GUID));
			Guid id = desktop.Value.GetId();
			if (id == Guid.Empty)
				return [];
			string name = GetName(desktop.Value);
			if (string.IsNullOrEmpty(name))
				name = GlimbarLocalization.TranslateFormat("Desktop {0}", i + 1);
			desktops[i] = new OverviewDesktop(id, name, id == currentId);
			foundCurrent |= id == currentId;
		}
		return foundCurrent ? desktops : [];
	}, []);

	private static string GetName(IVirtualDesktop desktop)
	{
		nint name = desktop.GetName();
		try { return MarshalString.FromAbi(name); }
		finally { MarshalString.DisposeAbi(name); }
	}

	internal static Guid? Adjacent(IReadOnlyList<OverviewDesktop> desktops, Guid id, int direction)
	{
		if (direction is not (-1 or 1))
			return null;
		for (int i = 0; i < desktops.Count; i++)
		{
			if (desktops[i].Id == id)
			{
				int next = i + direction;
				return next >= 0 && next < desktops.Count ? desktops[next].Id : null;
			}
		}
		return null;
	}

	public bool Switch(Guid id) => WithDesktop(id, (manager, desktop) => manager.SwitchDesktop(desktop) == 0);

	public bool Create() => WithManager(manager =>
	{
		using var created = Hold(manager.CreateDesktop());
		return true;
	}, false);

	public bool Rename(Guid id, string name) => !string.IsNullOrWhiteSpace(name) && !name.Contains('\0') &&
		WithDesktop(id, (manager, desktop) =>
		{
			using var text = new WindowsString(name);
			return manager.SetDesktopName(desktop, text.Handle) == 0;
		});

	internal static Guid? RemovalFallback(IReadOnlyList<OverviewDesktop> desktops, Guid id) =>
		Adjacent(desktops, id, -1) ?? Adjacent(desktops, id, 1);

	public bool Remove(Guid id)
	{
		if (id == Guid.Empty || RemovalFallback(List(), id) is not Guid other || other == id)
			return false;
		return WithDesktop(id, (manager, desktop) =>
		{
			using var target = Hold(manager.FindDesktop(other));
			return target.Value.GetId() == other && manager.RemoveDesktop(desktop, target.Value) == 0;
		});
	}

	public bool MoveWindow(nint window, Guid id) => window != 0 && WithDesktop(id, (manager, desktop) =>
	{
		// Some top-level HWNDs have no shell view. Do not substitute another window of the same process.
		if (_views!.GetViewForHwnd(window, out var result) != 0 || result is null)
			return false;
		using var view = Hold(result);
		return manager.CanViewMoveDesktops(view.Value) != 0 && manager.MoveViewToDesktop(view.Value, desktop) == 0;
	});

	public bool IsOnCurrentDesktop(nint window)
	{
		if (window == 0 || _disposed || !OperatingSystem.IsWindows())
			return false;

		// The documented window query works independently of the private management interface.
		if (HasShell() && Environment.TickCount64 >= _retryFilterAt)
		{
			try
			{
				_filter ??= (IVirtualDesktopManager)new VirtualDesktopManager();
				if (_filter.IsWindowOnCurrentVirtualDesktop(window, out int current) == 0)
					return current != 0;
			}
			catch (Exception)
			{
				Release(ref _filter);
				_retryFilterAt = Environment.TickCount64 + 1000;
			}
		}
		return Win32NativeApi.GetWindowThreadProcessId(window, out _) != 0 && !WindowControlBounds.IsCloaked(window);
	}

	private bool WithDesktop(Guid id, Func<IVirtualDesktopManagerInternal, IVirtualDesktop, bool> action) =>
		id != Guid.Empty && WithManager(manager =>
		{
			using var desktop = Hold(manager.FindDesktop(id));
			return desktop.Value.GetId() == id && action(manager, desktop.Value);
		}, false);

	private T WithManager<T>(Func<IVirtualDesktopManagerInternal, T> action, T unavailable)
	{
		if (!_canManage || _disposed || !HasShell() || Environment.TickCount64 < _retryManagerAt)
			return unavailable;
		try
		{
			if (_manager is null)
			{
				using var shell = Hold((IComServiceProvider)new ImmersiveShell());
				Guid views = typeof(IApplicationViewCollection).GUID;
				_views = shell.Value.QueryService(views, views) as IApplicationViewCollection ?? throw new COMException();
				_manager = shell.Value.QueryService(DesktopManagerService, typeof(IVirtualDesktopManagerInternal).GUID)
					as IVirtualDesktopManagerInternal ?? throw new COMException();
			}
			return action(_manager);
		}
		catch (Exception exception)
		{
			// Never replay a mutation: Explorer might have completed it before disconnecting.
			if (_manager is null)
				_retryManagerAt = Environment.TickCount64 + 1000;
			Release(ref _manager);
			Release(ref _views);
			PlatformLog.Log($"Task view: desktop operation failed (0x{exception.HResult:X8}).");
			return unavailable;
		}
	}

	private bool HasShell()
	{
		nint window = GetShellWindow();
		if (window != _shellWindow)
		{
			Reset();
			_shellWindow = window;
		}
		return window != 0;
	}

	public void Dispose()
	{
		_disposed = true;
		Reset();
	}

	private void Reset()
	{
		Release(ref _filter);
		Release(ref _manager);
		Release(ref _views);
		_retryFilterAt = _retryManagerAt = 0;
	}

	private static void Release<T>(ref T? value) where T : class
	{
		if (value is not null)
			Marshal.ReleaseComObject(value);
		value = null;
	}

	private static ComReference<T> Hold<T>(T value) where T : class => new(value);

	private readonly ref struct ComReference<T>(T value) where T : class
	{
		public T Value { get; } = value ?? throw new COMException();
		public void Dispose() => Marshal.ReleaseComObject(Value);
	}

	[DllImport("user32.dll")]
	private static extern nint GetShellWindow();

	[ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
	private class VirtualDesktopManager { }

	[ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IVirtualDesktopManager
	{
		[PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint window, out int current);
	}

	[ComImport, Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239")]
	private class ImmersiveShell { }

	[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IComServiceProvider
	{
		[return: MarshalAs(UnmanagedType.IUnknown)]
		object QueryService(in Guid service, in Guid iid);
	}

	[ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IObjectArray
	{
		int GetCount();
		IVirtualDesktop GetAt(int index, in Guid iid);
	}

	// Windows 11 24H2 ABI (Ciantic/VirtualDesktopAccessor, interfaces.rs). Keep the exact IIDs and slot order.
	[ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IVirtualDesktopManagerInternal
	{
		int GetCount();
		[PreserveSig] int MoveViewToDesktop(IApplicationView view, IVirtualDesktop desktop);
		int CanViewMoveDesktops(IApplicationView view);
		IVirtualDesktop GetCurrentDesktop();
		IObjectArray GetDesktops();
		IVirtualDesktop GetAdjacentDesktop(IVirtualDesktop desktop, int direction);
		[PreserveSig] int SwitchDesktop(IVirtualDesktop desktop);
		void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
		IVirtualDesktop CreateDesktop();
		void MoveDesktop(IVirtualDesktop desktop, int index);
		[PreserveSig] int RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
		IVirtualDesktop FindDesktop(in Guid id);
		void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray include, out IObjectArray exclude);
		[PreserveSig] int SetDesktopName(IVirtualDesktop desktop, nint name);
	}

	[ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IVirtualDesktop
	{
		int IsViewVisible(IApplicationView view);
		Guid GetId();
		nint GetName();
	}

	[ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IApplicationViewCollection
	{
		IObjectArray GetViews();
		IObjectArray GetViewsByZOrder();
		IObjectArray GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id);
		[PreserveSig] int GetViewForHwnd(nint window, out IApplicationView? view);
	}

	[ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IApplicationView { }
}
