using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed partial class WindowIconService
{
	private const string FolderIconKey = "::folder";
	private readonly Dictionary<string, ImageSource?> _installedAppIconCache = new(StringComparer.OrdinalIgnoreCase);

	internal ImageSource? GetAppIcon(string appPath)
	{
		appPath = StartMenuPinPath.Expand(appPath);
		if (TryGetInstalledAppIcon(appPath, out ImageSource? value))
		{
			return value;
		}
		ImageSource? imageSource = null;
		nint iconHandle = InstalledAppCatalog.LoadIconHandle(appPath);
		if (iconHandle != 0)
		{
			try
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
			catch (Exception)
			{
				imageSource = null;
			}
			finally
			{
				DestroyIcon(iconHandle);
			}
		}
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(appPath, out ImageSource? existing))
			{
				return existing;
			}
			_installedAppIconCache[appPath] = imageSource;
			return imageSource;
		}
	}

	internal bool TryGetInstalledAppIcon(string appPath, out ImageSource? value)
	{
		lock (_installedAppIconCache)
		{
			return _installedAppIconCache.TryGetValue(appPath, out value);
		}
	}

	internal ImageSource? GetFolderIcon()
	{
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(FolderIconKey, out ImageSource? cached))
			{
				return cached;
			}
		}
		ImageSource? imageSource = null;
		nint iconHandle = InstalledAppCatalog.LoadFolderIconHandle(32);
		if (iconHandle != 0)
		{
			try
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
			catch
			{
				imageSource = null;
			}
			finally
			{
				DestroyIcon(iconHandle);
			}
		}
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(FolderIconKey, out ImageSource? existing))
			{
				return existing;
			}
			_installedAppIconCache[FolderIconKey] = imageSource;
		}
		return imageSource;
	}

	[DllImport("user32.dll", EntryPoint = "DestroyIcon")]
	private static extern bool DestroyIcon(nint iconHandle);
}
