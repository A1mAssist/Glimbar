using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class ShortcutResolver
{
	public struct ShellLinkPropertyKey
	{
		public Guid FormatId;

		public uint PropertyId;
	}

	[ComImport]
	[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellLinkPropertyStore
	{
		int GetCount(out uint count);

		int GetAt(uint index, out ShellLinkPropertyKey key);

		[PreserveSig]
		int GetValue(ref ShellLinkPropertyKey key, nint propVariant);

		int SetValue(ref ShellLinkPropertyKey key, nint propVariant);

		int Commit();
	}

	[ComImport]
	[Guid("0000010b-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellLinkPersistFile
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
	[Guid("000214F9-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellLinkW
	{
		void GetPath([Out][MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, nint findData, uint flags);

		void GetIDList(out nint itemIdList);

		void SetIDList(nint itemIdList);

		void GetDescription([Out][MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int capacity);

		void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);

		void GetWorkingDirectory([Out][MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int capacity);

		void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);

		void GetArguments([Out][MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int capacity);
	}

	[ComImport]
	[Guid("00021401-0000-0000-C000-000000000046")]
	private class ShellLinkComObject
	{
	}

	private const int PathCapacity = 1024;

	private const int VariantSize = 32;

	private const short UnicodeStringType = 31;

	private static readonly Guid AppUserModelFormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

	private const uint AppIdPropertyId = 5u;

	public static (string Target, string AppId, string Arguments) ResolveShortcut(string shortcutPath)
	{
		object? linkObject = null;
		try
		{
			linkObject = new ShellLinkComObject();
			((IShellLinkPersistFile)linkObject).Load(shortcutPath, 0);
			IShellLinkW shellLink = (IShellLinkW)linkObject;
			StringBuilder targetBuffer = new StringBuilder(PathCapacity);
			shellLink.GetPath(targetBuffer, targetBuffer.Capacity, 0, 0u);
			StringBuilder argumentsBuffer = new StringBuilder(PathCapacity);
			shellLink.GetArguments(argumentsBuffer, argumentsBuffer.Capacity);
			return (Target: Environment.ExpandEnvironmentVariables(targetBuffer.ToString()), AppId: ReadAppId((IShellLinkPropertyStore)linkObject), Arguments: argumentsBuffer.ToString());
		}
		catch (Exception exception) when (exception is COMException || exception is IOException || exception is UnauthorizedAccessException || exception is InvalidCastException)
		{
			AppLogger.Log("Shortcut " + Path.GetFileName(shortcutPath) + ": " + exception.Message);
			return (Target: "", AppId: "", Arguments: "");
		}
		finally
		{
			if (linkObject != null)
			{
				Marshal.ReleaseComObject(linkObject);
			}
		}
	}

	private static string ReadAppId(IShellLinkPropertyStore propertyStore)
	{
		ShellLinkPropertyKey appIdKey = new ShellLinkPropertyKey
		{
			FormatId = AppUserModelFormatId,
			PropertyId = AppIdPropertyId
		};
		nint appIdVariant = Marshal.AllocCoTaskMem(VariantSize);
		try
		{
			for (int index = 0; index < VariantSize; index++)
			{
				Marshal.WriteByte(appIdVariant, index, 0);
			}
			if (propertyStore.GetValue(ref appIdKey, appIdVariant) != 0)
			{
				return "";
			}
			string? appId = ((Marshal.ReadInt16(appIdVariant) == UnicodeStringType) ? (Marshal.PtrToStringUni(Marshal.ReadIntPtr(appIdVariant, 8)) ?? "") : "");
			PropVariantClear(appIdVariant);
			return appId;
		}
		finally
		{
			Marshal.FreeCoTaskMem(appIdVariant);
		}
	}

	[DllImport("ole32.dll", EntryPoint = "PropVariantClear")]
	private static extern int PropVariantClear(nint propVariant);
}
