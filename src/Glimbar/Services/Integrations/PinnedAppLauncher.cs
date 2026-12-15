using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class PinnedAppLauncher : IDisposable
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct StartMenuAppRecord
	{
		public nint IconHandle;

		public int IconIndex;

		public uint Attributes;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string DisplayName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
		public string TypeName;
	}

	public const int SlotCount = 6;

	private static readonly string[] DescriptionPrefixes = new string[5]
	{
		"Microsoft ",
		"Windows ",
		"Google ",
		"Adobe ",
		"Mozilla "
	};

	private readonly Dictionary<string, LaunchSlot> _slotsByPath = new Dictionary<string, LaunchSlot>(StringComparer.OrdinalIgnoreCase);

	public IReadOnlyList<LaunchSlot> Slots { get; private set; } = Enumerable.Repeat(LaunchSlot.Empty, SlotCount).ToArray();

	private const uint ShellIconFlag = 256u;

	private const uint NormalFileAttributes = 0u;

	public void SetPinnedApps(IReadOnlyList<string> pinnedPaths)
	{
		LaunchSlot[] slots = new LaunchSlot[SlotCount];
		for (int index = 0; index < SlotCount; index++)
		{
			string path = ((index < pinnedPaths.Count) ? pinnedPaths[index].Trim() : "");
			slots[index] = ((path.Length == 0) ? LaunchSlot.Empty : GetOrCreateSlot(path));
		}
		Slots = slots;
		string[] removedPaths = _slotsByPath.Keys.Where((string appPath) => !slots.Any((LaunchSlot slot) => string.Equals(slot.Path, appPath, StringComparison.OrdinalIgnoreCase))).ToArray();
		foreach (string key in removedPaths)
		{
			_slotsByPath[key].Icon?.Dispose();
			_slotsByPath.Remove(key);
		}
	}

	public static bool TryLaunch(LaunchSlot slot)
	{
		if (slot.IsEmpty)
		{
			return false;
		}
		try
		{
			string workingDirectory = (InstalledAppCatalog.IsAppsFolderPath(slot.Path) ? "" : (Path.GetDirectoryName(slot.Path) ?? ""));
			ProcessStartInfo startInfo;
			if (AppLaunchPathResolver.GetSquirrelFallbackCommand(slot.Path, File.Exists) is { } fallback)
			{
				startInfo = new ProcessStartInfo(fallback.Program, fallback.Arguments)
				{
					UseShellExecute = true
				};
			}
			else
			{
				startInfo = new ProcessStartInfo(slot.Path)
				{
					UseShellExecute = true,
					WorkingDirectory = workingDirectory
				};
			}
			ShellApplicationLauncher.LaunchWithExplorerFallback(startInfo);
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Launch failed for " + slot.Path + ": " + exception.Message);
			return false;
		}
	}

	private LaunchSlot GetOrCreateSlot(string path)
	{
		if (_slotsByPath.TryGetValue(path, out LaunchSlot? cached))
		{
			return cached;
		}
		LaunchSlot slot = new LaunchSlot(path, GetAppLabel(path), LoadAppIcon(path));
		_slotsByPath[path] = slot;
		return slot;
	}

	public static string GetAppLabel(string path)
	{
		if (InstalledAppCatalog.IsAppsFolderPath(path))
		{
			return StripAppPrefix(InstalledAppCatalog.GetDisplayName(path) ?? "App");
		}
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/'));
		string fallback = fileNameWithoutExtension.Length == 0 ? path : fileNameWithoutExtension;
		if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				string description = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim();
				foreach (string prefix in DescriptionPrefixes)
				{
					if (description.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && description.Length > prefix.Length + 1)
					{
						description = description.Substring(prefix.Length).Trim();
					}
				}
				int length = description.Length;
				if (length > 0 && length <= 24)
				{
					return description;
				}
			}
			catch (Exception)
			{
				return fallback;
			}
		}
		return fallback;
	}

	private static string StripAppPrefix(string label)
	{
		foreach (string prefix in DescriptionPrefixes)
		{
			if (label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && label.Length > prefix.Length + 1)
			{
				return label.Substring(prefix.Length).Trim();
			}
		}
		return label;
	}

	internal static SKImage? LoadAppIcon(string path)
	{
		StartMenuAppRecord fileInfo = default;
		if (InstalledAppCatalog.IsAppsFolderPath(path))
		{
			fileInfo.IconHandle = InstalledAppCatalog.LoadIconHandle(path);
		}
		else if (SHGetFileInfo(path, NormalFileAttributes, ref fileInfo, (uint)Marshal.SizeOf<StartMenuAppRecord>(), ShellIconFlag) == 0)
		{
			return null;
		}
		if (fileInfo.IconHandle == 0)
		{
			return null;
		}
		try
		{
			using Icon icon = Icon.FromHandle(fileInfo.IconHandle);
			using Bitmap bitmap = icon.ToBitmap();
			using MemoryStream memoryStream = new MemoryStream();
			bitmap.Save(memoryStream, ImageFormat.Png);
			memoryStream.Position = 0L;
			return SKImage.FromEncodedData(memoryStream);
		}
		catch (Exception exception)
		{
			AppLogger.Log("No icon for " + path + ": " + exception.Message);
			return null;
		}
		finally
		{
			DestroyIcon(fileInfo.IconHandle);
		}
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfo")]
	private static extern nint SHGetFileInfo(string path, uint fileAttributes, ref StartMenuAppRecord fileInfo, uint fileInfoSize, uint flags);

	[DllImport("user32.dll", EntryPoint = "DestroyIcon")]
	private static extern bool DestroyIcon(nint icon);

	public void Dispose()
	{
		foreach (LaunchSlot value in _slotsByPath.Values)
		{
			value.Icon?.Dispose();
		}
		_slotsByPath.Clear();
	}
}
