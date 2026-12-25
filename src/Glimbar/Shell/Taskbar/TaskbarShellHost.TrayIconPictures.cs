using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private readonly TrayIconPictureStore _trayIconPictures = new();

	private sealed class TrayIconPictureStore
	{
		private static readonly string _path = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "tray-icons");

		private readonly object _gate = new();
		private readonly TrayIconPictureCache _cache = Load();
		private bool _writePending;
		private bool _writeInProgress;

		public byte[]? Find(string primaryKey, string executablePath)
		{
			string? executableKey = TrayIconPictureCache.BuildExecutableKey(HiddenTrayIconResolver.NormalizeExecutablePath(executablePath));
			lock (_gate)
				return _cache.Find(primaryKey, executableKey);
		}

		public bool RememberLive(string key, SKImage image, string executablePath)
		{
			byte[]? picture = Encode(image);
			if (picture is null)
				return false;
			string? executableKey = TrayIconPictureCache.BuildExecutableKey(executablePath);
			bool changed;
			lock (_gate)
			{
				changed = _cache.Put(key, picture);
				if (executableKey is not null && !executableKey.Equals(key, StringComparison.OrdinalIgnoreCase))
					changed |= _cache.Put(executableKey, picture);
			}
			if (changed)
				ScheduleWrite();
			return true;
		}

		private static byte[]? Encode(SKImage image)
		{
			try
			{
				using SKData? data = image.Encode(SKEncodedImageFormat.Png, 100);
				return data?.ToArray();
			}
			catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or OutOfMemoryException)
			{
				AppLogger.Log("Taskbar: a live tray icon picture could not be encoded: " + exception.Message);
				return null;
			}
		}

		private void ScheduleWrite()
		{
			lock (_gate)
			{
				_writePending = true;
				if (_writeInProgress)
					return;
				_writeInProgress = true;
			}
			_ = Task.Run(WritePending);
		}

		private void WritePending()
		{
			while (true)
			{
				string[] lines;
				lock (_gate)
				{
					if (!_writePending)
					{
						_writeInProgress = false;
						return;
					}
					_writePending = false;
					lines = _cache.Serialize().ToArray();
				}
				try
				{
					string temporaryPath = _path + ".tmp";
					File.WriteAllLines(temporaryPath, lines, new UTF8Encoding(false));
					File.Move(temporaryPath, _path, overwrite: true);
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
				{
					AppLogger.Log("Taskbar: the latest tray icon pictures could not be kept: " + exception.Message);
				}
			}
		}

		private static TrayIconPictureCache Load()
		{
			try
			{
				return File.Exists(_path)
					? TrayIconPictureCache.Parse(File.ReadLines(_path, Encoding.UTF8))
					: new TrayIconPictureCache();
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				AppLogger.Log("Taskbar: kept tray icon pictures could not be read: " + exception.Message);
				return new TrayIconPictureCache();
			}
		}
	}
}
