using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Interop;

internal static class ShellItemResolver
{
	[ComImport]
	[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IShellItem
	{
		void BindToHandler(nint bindContext, ref Guid handlerId, ref Guid interfaceId, out nint result);

		void GetParent(out IShellItem parent);

		void GetDisplayName(uint displayNameType, out nint displayName);

		void GetAttributes(uint attributeMask, out uint attributes);

		void Compare(IShellItem other, uint hint, out int order);
	}

	private const uint NormalDisplayName = 0u;

	private const uint FileSystemPath = 2147647488u;

	public static string? GetDisplayName(string parsingName)
	{
		nint displayNamePtr = 0;
		try
		{
			SHCreateItemFromParsingName(parsingName, 0, typeof(IShellItem).GUID, out IShellItem shellItem);
			try
			{
				shellItem.GetDisplayName(NormalDisplayName, out displayNamePtr);
				string? displayName = Marshal.PtrToStringUni(displayNamePtr);
				return string.IsNullOrWhiteSpace(displayName) ? null : displayName;
			}
			finally
			{
				Marshal.ReleaseComObject(shellItem);
			}
		}
		catch (Exception exception) when (exception is COMException || exception is FileNotFoundException || exception is ArgumentException || exception is InvalidCastException)
		{
			return null;
		}
		finally
		{
			if (displayNamePtr != 0)
			{
				Marshal.FreeCoTaskMem(displayNamePtr);
			}
		}
	}

	public static string? GetFileSystemPathFromIdList(byte[] itemIdList)
	{
		nint pidl = Marshal.AllocCoTaskMem(itemIdList.Length);
		nint pathPtr = 0;
		try
		{
			Marshal.Copy(itemIdList, 0, pidl, itemIdList.Length);
			SHCreateItemFromIDList(pidl, typeof(IShellItem).GUID, out IShellItem shellItem);
			try
			{
				shellItem.GetDisplayName(FileSystemPath, out pathPtr);
				string? path = Marshal.PtrToStringUni(pathPtr);
				return string.IsNullOrWhiteSpace(path) ? null : path;
			}
			finally
			{
				Marshal.ReleaseComObject(shellItem);
			}
		}
		catch (Exception exception) when (exception is COMException || exception is FileNotFoundException || exception is ArgumentException || exception is InvalidCastException)
		{
			return null;
		}
		finally
		{
			if (pathPtr != 0)
			{
				Marshal.FreeCoTaskMem(pathPtr);
			}
			Marshal.FreeCoTaskMem(pidl);
		}
	}

	[DllImport("shell32.dll", EntryPoint = "SHCreateItemFromIDList", PreserveSig = false)]
	private static extern void SHCreateItemFromIDList(nint itemIdList, [MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId, out IShellItem shellItem);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName", PreserveSig = false)]
	private static extern void SHCreateItemFromParsingName(string path, nint bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId, out IShellItem shellItem);
}
