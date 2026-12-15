using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class ShortcutCreator
{
	public struct ShellPropertyKey
	{
		public Guid FormatId;

		public uint PropertyId;
	}

	[ComImport]
	[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellPropertyStore
	{
		int GetCount(out uint count);

		int GetAt(uint index, out ShellPropertyKey key);

		int GetValue(ref ShellPropertyKey key, nint propVariant);

		int SetValue(ref ShellPropertyKey key, nint propVariant);

		int Commit();
	}

	[ComImport]
	[Guid("0000010b-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPersistFile
	{
		void GetClassID(out Guid classId);

		[PreserveSig]
		int IsDirty();

		void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, int mode);

		void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

		void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);

		void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
	}

	[ComImport]
	[Guid("00021401-0000-0000-C000-000000000046")]
	private class ShellLink
	{
	}

	private static readonly Guid AppUserModelFormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

	private const uint AppIdPropertyId = 5u;

	private const int VariantSize = 32;

	private const int ReadWriteAccess = 2;

	private static IEnumerable<string> EnumerateShortcutPaths()
	{
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		yield return Path.Combine(folderPath, "Microsoft\\Windows\\Start Menu\\Programs\\Glimbar\\Glimbar.lnk");
		yield return Path.Combine(folderPath, "Microsoft\\Internet Explorer\\Quick Launch\\User Pinned\\TaskBar\\Glimbar.lnk");
		yield return Path.Combine(folderPath, "Microsoft\\Windows\\Start Menu\\Programs\\Startup\\Glimbar.lnk");
		yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Glimbar.lnk");
	}

	public static void UpdateExistingShortcutAppIds()
	{
		foreach (string shortcutPath in EnumerateShortcutPaths())
		{
			if (File.Exists(shortcutPath))
			{
				try
				{
					UpdateShortcutApplicationId(shortcutPath);
				}
				catch (Exception exception)
				{
					AppLogger.Log("Shortcut app id (" + Path.GetFileName(shortcutPath) + "): " + exception.Message);
				}
			}
		}
	}

	private static void UpdateShortcutApplicationId(string shortcutPath)
	{
		object shellLink = new ShellLink();
		nint appIdVariant = IntPtr.Zero;
		try
		{
			((IPersistFile)shellLink).Load(shortcutPath, ReadWriteAccess);
			IShellPropertyStore store = (IShellPropertyStore)shellLink;
			appIdVariant = Marshal.AllocCoTaskMem(VariantSize);
			for (int index = 0; index < VariantSize; index++)
			{
				Marshal.WriteByte(appIdVariant, index, 0);
			}
			ShellPropertyKey appIdKey = new ShellPropertyKey
			{
				FormatId = AppUserModelFormatId,
				PropertyId = AppIdPropertyId
			};
			if (store.SetValue(ref appIdKey, appIdVariant) == 0 && store.Commit() == 0)
			{
				((IPersistFile)shellLink).Save(shortcutPath, true);
			}
		}
		finally
		{
			if (appIdVariant != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(appIdVariant);
			}
			Marshal.ReleaseComObject(shellLink);
		}
	}
}
