using System;
using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

internal static class WindowPropertyStore
{
	public struct PropertyKey
	{
		public Guid FormatId;

		public uint PropertyId;
	}

	[ComImport]
	[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPropertyStore
	{
		int GetCount(out uint count);

		int GetAt(uint index, out PropertyKey key);

		[PreserveSig]
		int GetValue(ref PropertyKey key, nint value);

		int SetValue(ref PropertyKey key, nint value);

		int Commit();
	}

	private const int _propVariantSize = 32;

	private const short _vtLpwstrType = 31;

	private static readonly Guid _titleFormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

	private const uint _titlePropertyId = 2u;

	public static string GetWindowTitle(nint hWnd)
	{
		if (hWnd == 0)
		{
			return "";
		}
		Guid interfaceId = typeof(IPropertyStore).GUID;
		if (ShGetPropertyStoreForWindow(hWnd, ref interfaceId, out IPropertyStore? store) != 0 || store == null)
		{
			return "";
		}
		nint variant = Marshal.AllocCoTaskMem(_propVariantSize);
		try
		{
			for (int index = 0; index < _propVariantSize; index++)
			{
				Marshal.WriteByte(variant, index, 0);
			}
			PropertyKey key = new PropertyKey
			{
				FormatId = _titleFormatId,
				PropertyId = _titlePropertyId
			};
			if (store.GetValue(ref key, variant) != 0)
			{
				return "";
			}
			string? result = ((Marshal.ReadInt16(variant) == _vtLpwstrType) ? (Marshal.PtrToStringUni(Marshal.ReadIntPtr(variant, 8)) ?? "") : "");
			PropVariantClear(variant);
			return result;
		}
		catch (Exception exception) when (exception is COMException or InvalidCastException)
		{
			return "";
		}
		finally
		{
			Marshal.FreeCoTaskMem(variant);
			Marshal.ReleaseComObject(store);
		}
	}

	[DllImport("shell32.dll", EntryPoint = "SHGetPropertyStoreForWindow")]
	private static extern int ShGetPropertyStoreForWindow(nint hWnd, ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

	[DllImport("ole32.dll", EntryPoint = "PropVariantClear")]
	private static extern int PropVariantClear(nint propVariant);
}
