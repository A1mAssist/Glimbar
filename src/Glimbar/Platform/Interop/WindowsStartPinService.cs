using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal sealed record WindowsStartPinResult(bool Success, string? Error = null);

/// <summary>
/// Uses the shell's own unpin command. The canonical verb name does not depend on the
/// display language, unlike the text shown by FolderItem.Verbs().
/// </summary>
internal static class WindowsStartPinService
{
	private const uint GcsVerbW = 4;
	private const uint CmfNormal = 0;
	private const uint CommandIdFirst = 1;
	private const uint CommandIdLast = 0x7fff;
	private const int VerbBufferLength = 260;
	private static readonly TimeSpan _shellTimeout = TimeSpan.FromSeconds(10);
	private static readonly Guid _shellFolderId = new("000214E6-0000-0000-C000-000000000046");
	private static readonly Guid _contextMenuId = new("000214e4-0000-0000-c000-000000000046");
	private static readonly string[] _unpinVerbs = ["UnpinFromStartScreen", "UnpinFromStart", "startunpin"];

	[StructLayout(LayoutKind.Sequential)]
	private struct InvokeCommandInfo
	{
		public uint Size;

		public uint Mask;

		public nint Window;

		public nint Verb;

		public nint Parameters;

		public nint Directory;

		public int Show;

		public uint HotKey;

		public nint Icon;

		public nint Title;
	}

	[ComImport]
	[Guid("000214E6-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellFolder
	{
		[PreserveSig]
		int ParseDisplayName(nint window, nint bindContext, [MarshalAs(UnmanagedType.LPWStr)] string name, ref uint eaten, out nint pidl, ref uint attributes);

		[PreserveSig]
		int EnumObjects(nint window, uint flags, out nint enumerator);

		[PreserveSig]
		int BindToObject(nint pidl, nint bindContext, ref Guid interfaceId, out nint instance);

		[PreserveSig]
		int BindToStorage(nint pidl, nint bindContext, ref Guid interfaceId, out nint storage);

		[PreserveSig]
		int CompareIds(nint parameter, nint firstPidl, nint secondPidl);

		[PreserveSig]
		int CreateViewObject(nint window, ref Guid interfaceId, out nint view);

		[PreserveSig]
		int GetAttributesOf(uint itemCount, nint items, ref uint attributes);

		[PreserveSig]
		int GetUIObjectOf(nint window, uint itemCount, ref nint items, ref Guid interfaceId, nint reserved, out nint instance);

		[PreserveSig]
		int GetDisplayNameOf(nint pidl, uint flags, out nint name);

		[PreserveSig]
		int SetNameOf(nint window, nint pidl, nint name, uint flags, out nint newPidl);
	}

	[ComImport]
	[Guid("000214e4-0000-0000-c000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IContextMenu
	{
		[PreserveSig]
		int QueryContextMenu(nint menu, uint index, uint commandIdFirst, uint commandIdLast, uint flags);

		[PreserveSig]
		int InvokeCommand(ref InvokeCommandInfo command);

		[PreserveSig]
		int GetCommandString(UIntPtr commandId, uint type, nint reserved, nint text, uint length);
	}

	public static WindowsStartPinResult UnpinFromStart(string shellPath)
	{
		if (string.IsNullOrWhiteSpace(shellPath))
		{
			return new WindowsStartPinResult(false, "The app has no shell path.");
		}
		return Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
			? UnpinOnSta(shellPath)
			: RunUnpinOnStaThread(shellPath);
	}

	private static WindowsStartPinResult RunUnpinOnStaThread(string shellPath)
	{
		WindowsStartPinResult result = new(false, "The Windows shell did not answer.");
		using ManualResetEventSlim finished = new(false);
		Thread thread = new(() =>
		{
			try
			{
				result = UnpinOnSta(shellPath);
			}
			catch (Exception exception)
			{
				result = new WindowsStartPinResult(false, exception.Message);
			}
			finally
			{
				finished.Set();
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar Start unpin"
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		if (!finished.Wait(_shellTimeout))
		{
			return new WindowsStartPinResult(false, "The Windows shell did not answer.");
		}
		return result;
	}

	private static WindowsStartPinResult UnpinOnSta(string shellPath)
	{
		nint pidl = default;
		nint folderPointer = default;
		nint menuPointer = default;
		nint popupMenu = default;
		object? folderObject = null;
		object? menuObject = null;
		try
		{
			int result = SHParseDisplayName(shellPath, default, out pidl, 0u, out _);
			if (result < 0)
			{
				return Failure("The Windows shell could not resolve the app", result);
			}
			Guid folderId = _shellFolderId;
			result = SHBindToParent(pidl, ref folderId, out folderPointer, out nint childPidl);
			if (result < 0)
			{
				return Failure("The Windows shell could not read the app's menu", result);
			}
			folderObject = Marshal.GetObjectForIUnknown(folderPointer);
			IShellFolder folder = (IShellFolder)folderObject;
			Guid menuId = _contextMenuId;
			result = folder.GetUIObjectOf(default, 1u, ref childPidl, ref menuId, default, out menuPointer);
			if (result < 0)
			{
				return Failure("The Windows shell could not read the app's menu", result);
			}
			menuObject = Marshal.GetObjectForIUnknown(menuPointer);
			IContextMenu menu = (IContextMenu)menuObject;
			popupMenu = CreatePopupMenu();
			if (popupMenu == default)
			{
				return new WindowsStartPinResult(false, "The Windows shell could not prepare the app's menu.");
			}
			result = menu.QueryContextMenu(popupMenu, 0u, CommandIdFirst, CommandIdLast, CmfNormal);
			if (result < 0)
			{
				return Failure("The Windows shell could not prepare the app's menu", result);
			}
			int commandCount = result & 0xffff;
			int commandOffset = FindCommand(menu, commandCount, _unpinVerbs);
			if (commandOffset < 0)
			{
				return new WindowsStartPinResult(false, "Windows has no command to unpin this app from Start.");
			}
			InvokeCommandInfo command = new()
			{
				Size = (uint)Marshal.SizeOf<InvokeCommandInfo>(),
				Verb = (nint)commandOffset,
				Show = 1
			};
			result = menu.InvokeCommand(ref command);
			if (result < 0)
			{
				return Failure("Windows could not unpin the app from Start", result);
			}
			return new WindowsStartPinResult(true);
		}
		catch (Exception exception) when (exception is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
		{
			AppLogger.Log("Start: Windows Start unpin command failed: " + exception.Message);
			return new WindowsStartPinResult(false, exception.Message);
		}
		finally
		{
			if (popupMenu != default)
			{
				DestroyMenu(popupMenu);
			}
			if (menuObject is not null)
			{
				Marshal.FinalReleaseComObject(menuObject);
			}
			if (menuPointer != default)
			{
				Marshal.Release(menuPointer);
			}
			if (folderObject is not null)
			{
				Marshal.FinalReleaseComObject(folderObject);
			}
			if (folderPointer != default)
			{
				Marshal.Release(folderPointer);
			}
			if (pidl != default)
			{
				Marshal.FreeCoTaskMem(pidl);
			}
		}
	}

	private static int FindCommand(IContextMenu menu, int commandCount, string[] canonicalNames)
	{
		nint buffer = Marshal.AllocHGlobal(VerbBufferLength * sizeof(char));
		try
		{
			for (int index = 0; index < commandCount; index++)
			{
				Marshal.WriteInt16(buffer, 0);
				int result = menu.GetCommandString((UIntPtr)(uint)index, GcsVerbW, default, buffer, VerbBufferLength);
				if (result != 0)
				{
					continue;
				}
				string? verbName = Marshal.PtrToStringUni(buffer);
				if (string.IsNullOrEmpty(verbName))
				{
					continue;
				}
				foreach (string canonicalName in canonicalNames)
				{
					if (string.Equals(verbName, canonicalName, StringComparison.OrdinalIgnoreCase))
					{
						return index;
					}
				}
			}
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
		return -1;
	}

	private static WindowsStartPinResult Failure(string message, int result)
	{
		string detail = $"{message} (0x{result:X8}).";
		AppLogger.Log("Start: " + detail);
		return new WindowsStartPinResult(false, detail);
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);

	[DllImport("shell32.dll")]
	private static extern int SHBindToParent(nint pidl, ref Guid interfaceId, out nint instance, out nint childPidl);

	[DllImport("user32.dll")]
	private static extern nint CreatePopupMenu();

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DestroyMenu(nint menu);
}
