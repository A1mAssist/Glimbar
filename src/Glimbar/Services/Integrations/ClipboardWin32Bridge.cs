using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal sealed record ClipboardPicture
{
	public string Key { get; set; }

	public string Path { get; set; }

	public int Width { get; set; }

	public int Height { get; set; }

	public ClipboardPicture(string key, string path, int width, int height)
	{
		this.Key = key;
		this.Path = path;
		this.Width = width;
		this.Height = height;
	}

	public void Deconstruct(out string key, out string path, out int width, out int height)
	{
		key = Key;
		path = Path;
		width = Width;
		height = Height;
	}
}

internal sealed class ClipboardWin32Bridge
{
	private const string ImagePrefix = "\u0001image:";

	private const int MaxImageBytes = 60000000;

	private const int MaxClipboardOpenAttempts = 10;

	private const int ClipboardRetryDelayMs = 15;

	private static readonly string[] ExcludedFormatNames = new string[2]
	{
		"ExcludeClipboardContentFromMonitorProcessing",
		"Clipboard Viewer Ignore"
	};

	private readonly uint _clipboardViewerFormat;

	private readonly uint[] _excludedFormats;

	private readonly uint _imageFormat;

	private readonly uint _pngFormat;

	private readonly string _imageDirectory;

	private nint _windowHandle;

	public ClipboardWin32Bridge(string imageDirectory)
	{
		_clipboardViewerFormat = Win32NativeApi.RegisterClipboardFormat("CanIncludeInClipboardHistory");
		_imageFormat = Win32NativeApi.RegisterClipboardFormat("PNG");
		_pngFormat = Win32NativeApi.RegisterClipboardFormat("image/png");
		_excludedFormats = ExcludedFormatNames.Select(Win32NativeApi.RegisterClipboardFormat).ToArray();
		_imageDirectory = imageDirectory;
	}

	public void AttachWindow(OverlayWindow window, Action onClipboardUpdate)
	{
		_windowHandle = window.Handle;
		window.ClipboardUpdated += onClipboardUpdate;
		if (!Win32NativeApi.AddClipboardFormatListener(_windowHandle))
		{
			AppLogger.Log("AddClipboardFormatListener failed");
		}
	}

	public void RemoveListener()
	{
		if (_windowHandle != 0)
		{
			Win32NativeApi.RemoveClipboardFormatListener(_windowHandle);
		}
	}

	public bool IsCaptureCandidate()
	{
		return (Win32NativeApi.IsClipboardFormatAvailable(13u) || HasClipboardImage() || Win32NativeApi.IsClipboardFormatAvailable(15u))
			&& !_excludedFormats.Any((uint clipboardFormat) => clipboardFormat != 0 && Win32NativeApi.IsClipboardFormatAvailable(clipboardFormat));
	}

	public string? ReadClipboardText()
	{
		bool clipboardOpened = false;
		for (int index = 0; index < MaxClipboardOpenAttempts; index++)
		{
			if (clipboardOpened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(ClipboardRetryDelayMs);
		}
		if (!clipboardOpened)
		{
			return null;
		}
		try
		{
			if (IsExcludedFormat())
			{
				return null;
			}
			nint textHandle = Win32NativeApi.GetClipboardData(13u);
			if (textHandle == 0)
			{
				return null;
			}
			nint textPointer = Win32NativeApi.GlobalLock(textHandle);
			if (textPointer == 0)
			{
				return null;
			}
			try
			{
				int characterCount = (int)Math.Min((long)(Win32NativeApi.GlobalSize(textHandle) / 2), ClipboardHistoryPolicy.MaxTextLength + 1L);
				string text = Marshal.PtrToStringUni(textPointer, characterCount);
				int terminatorIndex = text.IndexOf('\0');
				return (terminatorIndex >= 0) ? text.Substring(0, terminatorIndex) : text;
			}
			finally
			{
				Win32NativeApi.GlobalUnlock(textHandle);
			}
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
	}

	public List<string>? ReadClipboardFiles()
	{
		if (!Win32NativeApi.IsClipboardFormatAvailable(15u))
		{
			return null;
		}
		bool clipboardOpened = false;
		for (int index = 0; index < MaxClipboardOpenAttempts; index++)
		{
			if (clipboardOpened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(ClipboardRetryDelayMs);
		}
		if (!clipboardOpened)
		{
			return null;
		}
		try
		{
			if (IsExcludedFormat())
			{
				return null;
			}
			nint dropHandle = Win32NativeApi.GetClipboardData(15u);
			if (dropHandle == 0)
			{
				return null;
			}
			uint fileCount = Math.Min(Win32NativeApi.DragQueryFile(dropHandle, uint.MaxValue, null, 0u), 50u);
			List<string> files = new List<string>();
			for (uint fileIndex = 0u; fileIndex < fileCount; fileIndex++)
			{
				uint pathLength = Win32NativeApi.DragQueryFile(dropHandle, fileIndex, null, 0u);
				if (pathLength != 0)
				{
					char[] pathBuffer = new char[pathLength + 1];
					if (Win32NativeApi.DragQueryFile(dropHandle, fileIndex, pathBuffer, pathLength + 1) != 0)
					{
						files.Add(new string(pathBuffer, 0, (int)pathLength));
					}
				}
			}
			return (files.Count > 0) ? files : null;
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
	}

	public bool HasClipboardImage()
	{
		if (!Win32NativeApi.IsClipboardFormatAvailable(17u) && !Win32NativeApi.IsClipboardFormatAvailable(8u))
		{
			return GetClipboardImageFormat() != 0;
		}
		return true;
	}

	private uint GetClipboardImageFormat()
	{
		if (_imageFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(_imageFormat))
		{
			if (_pngFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(_pngFormat))
			{
				return 0u;
			}
			return _pngFormat;
		}
		return _imageFormat;
	}

	public ClipboardPicture? ReadClipboardPicture(out string reason)
	{
		reason = "";
		byte[]? png = null;
		byte[]? bitmapBytes = null;
		int width = 0;
		int height = 0;
		bool opened = false;
		for (int index = 0; index < MaxClipboardOpenAttempts; index++)
		{
			if (opened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(ClipboardRetryDelayMs);
		}
		if (!opened)
		{
			reason = "another program held the clipboard";
			return null;
		}
		try
		{
			if (IsExcludedFormat())
			{
				reason = "its app marked it as not for the clipboard history";
				return null;
			}
			uint format = GetClipboardImageFormat();
			if (format != 0 && ReadClipboardBytes(format) is { } candidate && ClipboardPngSize.TryRead(candidate) is { } size)
			{
				png = candidate;
				(width, height) = size;
			}
			else
			{
				bitmapBytes = ReadClipboardBytes(Win32NativeApi.IsClipboardFormatAvailable(17u) ? 17u : 8u, ClipboardImageCodec.BitmapFileHeaderSize);
			}
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
		try
		{
			if (png is null)
			{
				if (bitmapBytes is null)
				{
					reason = "its app handed no picture over";
					return null;
				}
				using SKBitmap? bitmap = ClipboardImageCodec.DecodeBitmap(bitmapBytes);
				if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
				{
					reason = "not a bitmap Glimbar can read";
					return null;
				}
				width = bitmap.Width;
				height = bitmap.Height;
				png = ClipboardImageCodec.EncodePng(bitmap);
				if (png is null)
				{
					reason = "it could not be made into a PNG";
					return null;
				}
			}
			string imageId = Convert.ToHexString(SHA256.HashData(png)).Substring(0, 20).ToLowerInvariant();
			Directory.CreateDirectory(_imageDirectory);
			string imagePath = Path.Combine(_imageDirectory, imageId + ".png");
			if (!File.Exists(imagePath))
			{
				File.WriteAllBytes(imagePath, png);
			}
			return new ClipboardPicture(ImagePrefix + imageId, imagePath, width, height);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
		{
			reason = exception.Message;
			return null;
		}
	}

	private bool IsExcludedFormat()
	{
		if (_excludedFormats.Any(formatId => formatId != 0 && Win32NativeApi.IsClipboardFormatAvailable(formatId)))
		{
			return true;
		}
		if (_clipboardViewerFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(_clipboardViewerFormat))
		{
			return false;
		}
		nint dataHandle = Win32NativeApi.GetClipboardData(_clipboardViewerFormat);
		if (dataHandle == 0 || (long)Win32NativeApi.GlobalSize(dataHandle) < 4L)
		{
			return false;
		}
		nint dataPointer = Win32NativeApi.GlobalLock(dataHandle);
		if (dataPointer == 0)
		{
			return false;
		}
		try
		{
			return Marshal.ReadInt32(dataPointer) == 0;
		}
		finally
		{
			Win32NativeApi.GlobalUnlock(dataHandle);
		}
	}

	private static byte[]? ReadClipboardBytes(uint format, int offset = 0)
	{
		nint dataHandle = Win32NativeApi.GetClipboardData(format);
		if (dataHandle == 0)
		{
			return null;
		}
		long byteCount = (long)Win32NativeApi.GlobalSize(dataHandle);
		if (byteCount <= 0 || byteCount > MaxImageBytes)
		{
			return null;
		}
		nint dataPointer = Win32NativeApi.GlobalLock(dataHandle);
		if (dataPointer == 0)
		{
			return null;
		}
		try
		{
			byte[] buffer = new byte[offset + byteCount];
			Marshal.Copy(dataPointer, buffer, offset, (int)byteCount);
			return buffer;
		}
		finally
		{
			Win32NativeApi.GlobalUnlock(dataHandle);
		}
	}

	public static void WriteText(string text)
	{
		Clipboard.SetText(text);
	}

	public static void SetClipboardFiles(IReadOnlyList<string> files)
	{
		StringCollection stringCollection = new StringCollection();
		foreach (string item in files)
		{
			stringCollection.Add(item);
		}
		DataObject dataObject = new DataObject();
		dataObject.SetFileDropList(stringCollection);
		dataObject.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)));
		Clipboard.SetDataObject(dataObject, copy: true);
	}

	public static void SetClipboardImageFile(string path)
	{
		byte[] buffer = File.ReadAllBytes(path);
		BitmapImage bitmapImage = new BitmapImage();
		bitmapImage.BeginInit();
		bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
		bitmapImage.StreamSource = new MemoryStream(buffer);
		bitmapImage.EndInit();
		bitmapImage.Freeze();
		DataObject dataObject = new DataObject();
		dataObject.SetImage(bitmapImage);
		dataObject.SetData("PNG", new MemoryStream(buffer));
		Clipboard.SetDataObject(dataObject, copy: true);
	}
}
