using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Windows;

internal static class SnipSaver
{
	private const uint ClipboardDib = 8u;

	private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(60L);

	private static int _waitingForSnip;

	[DllImport("user32.dll", EntryPoint = "GetClipboardSequenceNumber")]
	private static extern uint GetClipboardSequenceNumber();

	[DllImport("user32.dll", EntryPoint = "IsClipboardFormatAvailable")]
	private static extern bool IsClipboardFormatAvailable(uint format);

	[DllImport("user32.dll", EntryPoint = "OpenClipboard", SetLastError = true)]
	private static extern bool OpenClipboard(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "CloseClipboard")]
	private static extern bool CloseClipboard();

	[DllImport("user32.dll", EntryPoint = "GetClipboardData")]
	private static extern nint GetClipboardData(uint format);

	[DllImport("kernel32.dll", EntryPoint = "GlobalLock")]
	private static extern nint GlobalLock(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GlobalUnlock")]
	private static extern bool GlobalUnlock(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GlobalSize")]
	private static extern nuint GlobalSize(nint handle);

	public static void WatchForSnipAndSave(Action<string> onSaved)
	{
		if (Interlocked.Exchange(ref _waitingForSnip, 1) == 1)
		{
			return;
		}
		uint initialClipboardSequence = GetClipboardSequenceNumber();
		DateTime startedAt = DateTime.Now;
		Task.Run(async () =>
		{
			try
			{
				DateTime deadlineUtc = DateTime.UtcNow + CaptureTimeout;
				while (DateTime.UtcNow < deadlineUtc)
				{
					await Task.Delay(250);
					if (GetClipboardSequenceNumber() != initialClipboardSequence)
					{
						if (IsClipboardFormatAvailable(ClipboardDib))
						{
							await Task.Delay(1500);
							string? savedPath = SaveSnip(startedAt);
							if (savedPath != null)
							{
								onSaved(savedPath);
							}
						}
						break;
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Snip save: " + exception.Message);
			}
			finally
			{
				Interlocked.Exchange(ref _waitingForSnip, 0);
			}
		});
	}

	private static string? SaveSnip(DateTime startedAt)
	{
		Directory.CreateDirectory(CaptureLibraryWatcher.GetScreenshotsFolder());
		string targetPath = GetUnusedPath(CaptureLibraryWatcher.GetScreenshotsFolder(), CaptureLibraryScanner.BuildSnipFileName(DateTime.Now));
		string? recentCapture = FindRecentCapture(startedAt);
		if (recentCapture != null)
		{
			File.Move(recentCapture, Path.ChangeExtension(targetPath, Path.GetExtension(recentCapture)));
			AppLogger.Log("Snip kept: " + Path.GetFileName(targetPath));
			return Path.ChangeExtension(targetPath, Path.GetExtension(recentCapture));
		}
		byte[]? dib = ReadClipboardDib();
		if (dib == null)
		{
			return null;
		}
		string partialPath = targetPath + ".part";
		using (MemoryStream stream = new MemoryStream(BuildBitmapFile(dib)))
		{
			using Bitmap bitmap = new Bitmap(stream);
			bitmap.Save(partialPath, ImageFormat.Png);
		}
		File.Move(partialPath, targetPath);
		AppLogger.Log("Snip saved: " + Path.GetFileName(targetPath));
		return targetPath;
	}

	private static string? FindRecentCapture(DateTime startedAt)
	{
		try
		{
			return (from fileInfo in new DirectoryInfo(CaptureLibraryWatcher.GetScreenshotsFolder()).EnumerateFiles()
					where fileInfo.CreationTime >= startedAt.AddSeconds(-1.0) && !fileInfo.Name.StartsWith("Snip ", StringComparison.OrdinalIgnoreCase) && CaptureLibraryScanner.ClassifyFileName(fileInfo.Name, false).HasValue
					orderby fileInfo.CreationTime descending
					select fileInfo).FirstOrDefault()?.FullName;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static string GetUnusedPath(string directory, string fileName)
	{
		string candidate = Path.Combine(directory, fileName);
		int suffix = 2;
		while (File.Exists(candidate))
		{
			candidate = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(fileName)} ({suffix}){Path.GetExtension(fileName)}");
			suffix++;
		}
		return candidate;
	}

	private static byte[]? ReadClipboardDib()
	{
		for (int index = 0; index < 5; index++)
		{
			if (OpenClipboard((nint)0))
			{
				break;
			}
			if (index == 4)
			{
				return null;
			}
			Thread.Sleep(60);
		}
		try
		{
			nint dibHandle = GetClipboardData(ClipboardDib);
			if (dibHandle == 0)
			{
				return null;
			}
			nint dibPointer = GlobalLock(dibHandle);
			if (dibPointer == 0)
			{
				return null;
			}
			try
			{
				int byteCount = (int)GlobalSize(dibHandle);
				if (byteCount < 40)
				{
					return null;
				}
				byte[] dib = new byte[byteCount];
				Marshal.Copy(dibPointer, dib, 0, byteCount);
				return dib;
			}
			finally
			{
				GlobalUnlock(dibHandle);
			}
		}
		finally
		{
			CloseClipboard();
		}
	}

	private static byte[] BuildBitmapFile(byte[] dib)
	{
		int headerSize = BitConverter.ToInt32(dib, 0);
		ushort bitsPerPixel = BitConverter.ToUInt16(dib, 14);
		int compression = BitConverter.ToInt32(dib, 16);
		int colorsUsed = BitConverter.ToInt32(dib, 32);
		int maskBytes = ((headerSize == 40) ? (compression switch
		{
			3 => 12,
			6 => 16,
			_ => 0,
		}) : 0);
		int paletteBytes = ((bitsPerPixel <= 8) ? (((colorsUsed > 0) ? colorsUsed : (1 << (int)bitsPerPixel)) * 4) : 0);
		byte[] bitmapFile = new byte[14 + dib.Length];
		bitmapFile[0] = 66;
		bitmapFile[1] = 77;
		BitConverter.GetBytes(bitmapFile.Length).CopyTo(bitmapFile, 2);
		BitConverter.GetBytes(14 + headerSize + maskBytes + paletteBytes).CopyTo(bitmapFile, 10);
		dib.CopyTo(bitmapFile, 14);
		return bitmapFile;
	}
}
