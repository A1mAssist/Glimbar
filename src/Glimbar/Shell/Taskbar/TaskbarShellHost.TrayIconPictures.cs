using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using ManagedShell.WindowsTray;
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
		private readonly Dictionary<string, ImageSource> _lastLiveSources = new(StringComparer.OrdinalIgnoreCase);
		private bool _writePending;
		private bool _writeInProgress;

		public byte[]? Find(string primaryKey, string executablePath)
		{
			string? executableKey = TrayIconPictureCache.BuildExecutableKey(HiddenTrayIconResolver.NormalizeExecutablePath(executablePath));
			lock (_gate)
				return _cache.Find(primaryKey, executableKey);
		}

		public void RememberLive(NotifyIcon icon, SKImage image, int processId)
		{
			if (icon.Icon is not { } source)
				return;
			string key = TaskbarAppKeyParser.BuildTrayIconKey(icon.Path, icon.GUID, icon.UID);
			if (_lastLiveSources.TryGetValue(key, out ImageSource? previous) && ReferenceEquals(previous, source))
				return;
			byte[]? picture = Encode(image);
			if (picture is null)
				return;
			string executablePath = processId > 0 ? HiddenTrayIconResolver.GetCanonicalProcessExecutablePath(processId) : "";
			if (executablePath.Length == 0)
				executablePath = HiddenTrayIconResolver.NormalizeExecutablePath(icon.Path);
			string? executableKey = TrayIconPictureCache.BuildExecutableKey(executablePath);
			bool changed;
			lock (_gate)
			{
				changed = _cache.Put(key, picture);
				if (executableKey is not null && !executableKey.Equals(key, StringComparison.OrdinalIgnoreCase))
					changed |= _cache.Put(executableKey, picture);
			}
			_lastLiveSources[key] = source;
			if (changed)
				ScheduleWrite();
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
