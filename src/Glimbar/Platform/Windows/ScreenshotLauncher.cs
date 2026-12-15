using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal static class ScreenshotLauncher
{
	private const int VirtualLeft = 76;

	private const int VirtualTop = 77;

	private const int VirtualWidth = 78;

	private const int VirtualHeight = 79;

	public static string SaveVirtualScreenCapture(string outputFolder)
	{
		Directory.CreateDirectory(outputFolder);
		int sourceX = GetSystemMetrics(VirtualLeft);
		int sourceY = GetSystemMetrics(VirtualTop);
		int width = Math.Max(1, GetSystemMetrics(VirtualWidth));
		int height = Math.Max(1, GetSystemMetrics(VirtualHeight));
		using Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
		using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
		{
			graphics.CopyFromScreen(sourceX, sourceY, 0, 0, bitmap.Size);
		}
		string basePath = Path.Combine(outputFolder, $"Screenshot {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
		string outputPath = basePath + ".png";
		int suffix = 2;
		while (File.Exists(outputPath))
		{
			outputPath = $"{basePath} ({suffix}).png";
			suffix++;
		}
		bitmap.Save(outputPath, ImageFormat.Png);
		return outputPath;
	}

	public static void LaunchSnippingTool()
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo("ms-screenclip:")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
		{
			AppLogger.Log("Snip: the snipping link would not open (" + exception.Message + "); pressing Win+Shift+S instead");
			KeyboardInputSender.TrySendChord(91, 16, 83);
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
	private static extern int GetSystemMetrics(int index);
}
