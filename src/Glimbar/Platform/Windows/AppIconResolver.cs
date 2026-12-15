using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Microsoft.Win32;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

internal static class AppIconResolver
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
		int GetCount(out uint propertyCount);

		int GetAt(uint index, out PropertyKey key);

		[PreserveSig]
		int GetValue(ref PropertyKey key, nint propVariant);

		int SetValue(ref PropertyKey key, nint propVariant);

		int Commit();
	}

	private const string AppsFolderPrefix = "shell:AppsFolder\\";

	private const long MaxLogoBytes = 4194304L;

	private const int MaxLogoDimension = 1024;

	private const int BestEffortProperties = 64;

	private const int VariantSize = 32;

	private const int VariantDataOffset = 8;

	private const short UnicodeStringType = 31;

	private const short UInt32Type = 19;

	private static readonly PropertyKey PackagePathKey = new PropertyKey
	{
		FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
		PropertyId = 15u
	};

	private static readonly PropertyKey LogoKey = new PropertyKey
	{
		FormatId = new Guid("86D40B4D-9069-443C-819A-2A54090DCCEC"),
		PropertyId = 2u
	};

	private static readonly PropertyKey TileColorKey = new PropertyKey
	{
		FormatId = new Guid("86D40B4D-9069-443C-819A-2A54090DCCEC"),
		PropertyId = 4u
	};

	public static bool IsPackagedAppEntry(string entry)
	{
		if (entry.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
		{
			return entry.Contains('!');
		}
		return false;
	}

	public static SKImage? LoadPackageLogo(string entry, int outputSize, int preferredAssetSize, (byte R, byte G, byte B) edge)
	{
		try
		{
			var (packagePath, logoPath, tileColor) = ReadLogoProperties(entry);
			if (packagePath.Length == 0 || logoPath.Length == 0)
			{
				return null;
			}
			string fullPath = Path.GetFullPath(Path.Combine(packagePath, logoPath));
			if (!fullPath.StartsWith(Path.GetFullPath(packagePath).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			string? directoryName = Path.GetDirectoryName(fullPath);
			if (directoryName == null || directoryName.Length <= 0 || !Directory.Exists(directoryName))
			{
				return null;
			}
			var selectedAsset = TaskbarIconSpecReader.SelectIconAsset(from path in Directory.EnumerateFiles(directoryName)
																	  select Path.GetFileName(path), Path.GetFileName(fullPath), preferredAssetSize, IsLightTheme());
			if (selectedAsset is { } asset)
			{
				if (!asset.Unplated && !TaskbarIconSpecReader.IsCloseToColorRef(edge, tileColor))
				{
					return null;
				}
				return DecodeLogo(Path.Combine(directoryName, asset.Name), outputSize, asset.Unplated);
			}
			return null;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is SecurityException || exception is ArgumentException || exception is NotSupportedException || exception is COMException || exception is InvalidCastException)
		{
			AppLogger.Log("App picture: " + exception.Message);
			return null;
		}
	}

	private static SKImage? DecodeLogo(string path, int outputSize, bool unplated)
	{
		if (new FileInfo(path).Length > MaxLogoBytes)
		{
			return null;
		}
		using SKCodec codec = SKCodec.Create(path);
		if (codec == null || codec.Info.Width > MaxLogoDimension || codec.Info.Height > MaxLogoDimension)
		{
			return null;
		}
		using SKBitmap bitmap = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
		if (bitmap == null)
		{
			return null;
		}
		Span<byte> pixels = bitmap.GetPixelSpan();
		if (!unplated && (TaskbarIconSpecReader.HasOpaqueBorder(pixels, bitmap.Width, bitmap.Height) || TaskbarIconSpecReader.IsMostlyWhite(pixels, bitmap.Width, bitmap.Height)))
		{
			return null;
		}
		using SKBitmap scaledBitmap = new SKBitmap(new SKImageInfo(outputSize, outputSize, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (!bitmap.ScalePixels(scaledBitmap.PeekPixels(), new SKSamplingOptions(SKCubicResampler.Mitchell)))
		{
			return null;
		}
		return SKImage.FromBitmap(scaledBitmap);
	}

	private static bool IsLightTheme()
	{
		using RegistryKey? personalizeKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
		object? lightTheme = personalizeKey?.GetValue("SystemUsesLightTheme");
		return lightTheme is int && (int)lightTheme == 1;
	}

	private static (string Package, string Logo, uint Tile) ReadLogoProperties(string entry)
	{
		Guid interfaceId = typeof(IPropertyStore).GUID;
		if (SHGetPropertyStoreFromParsingName(entry, 0, BestEffortProperties, ref interfaceId, out IPropertyStore? store) != 0 || store == null)
		{
			return (Package: "", Logo: "", Tile: 0u);
		}
		try
		{
			return (Package: ReadStringProperty(store, PackagePathKey), Logo: ReadStringProperty(store, LogoKey), Tile: ReadUIntProperty(store, TileColorKey));
		}
		finally
		{
			Marshal.ReleaseComObject(store);
		}
	}

	private static string ReadStringProperty(IPropertyStore store, PropertyKey key)
	{
		return ReadProperty(store, key, (nint ptr) => (Marshal.ReadInt16(ptr) != UnicodeStringType) ? "" : (Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr, VariantDataOffset)) ?? ""), "");
	}

	private static uint ReadUIntProperty(IPropertyStore store, PropertyKey key)
	{
		return ReadProperty(store, key, (nint ptr) => (Marshal.ReadInt16(ptr) == UInt32Type) ? ((uint)Marshal.ReadInt32(ptr, VariantDataOffset)) : 0u, 0u);
	}

	private static T ReadProperty<T>(IPropertyStore store, PropertyKey key, Func<nint, T> readVariant, T fallback)
	{
		nint variant = Marshal.AllocCoTaskMem(VariantSize);
		try
		{
			for (int index = 0; index < VariantSize; index++)
			{
				Marshal.WriteByte(variant, index, 0);
			}
			if (store.GetValue(ref key, variant) != 0)
			{
				return fallback;
			}
			T result = readVariant(variant);
			PropVariantClear(variant);
			return result;
		}
		finally
		{
			Marshal.FreeCoTaskMem(variant);
		}
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetPropertyStoreFromParsingName")]
	private static extern int SHGetPropertyStoreFromParsingName(string path, nint bindContext, int flags, ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

	[DllImport("ole32.dll", EntryPoint = "PropVariantClear")]
	private static extern int PropVariantClear(nint propVariant);
}
