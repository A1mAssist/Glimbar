using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController
{
	private const int PictureMaxWidth = 720;
	private const int PictureRefreshMilliseconds = 400;
	private const int AppIconSize = 96;
	private readonly Dictionary<nint, CachedIconBitmap> _pictures;
	private readonly Dictionary<string, SKImage?> _appIcons;
	private readonly Lock _cacheLock;
	private volatile bool _picturesChanged;
	private CancellationTokenSource? _refreshCancellation;
	private readonly List<CachedIconBitmap> _retiredPictures;
	private volatile bool _hasRetiredPictures;
	private readonly List<nint> _pictureOrder;
	private const int ForegroundCaptureDelayMilliseconds = 700;
	private nint _lastForegroundCaptureHandle;
	private int _lastForegroundCaptureWidth;
	private int _lastForegroundCaptureHeight;

	private void StartPictureRefreshWorker()
	{
		_refreshCancellation?.Cancel();
		CancellationTokenSource cancellation = new CancellationTokenSource();
		_refreshCancellation = cancellation;
		IReadOnlyList<RingWindow> windows = _windows;
		int selectedIndex = GetSelectedIndex();
		Thread thread = new Thread(() =>
		{
			try
			{
				RetireMissingPictures(windows);
				foreach (int index in Enumerable.Range(0, windows.Count).OrderBy(slot => slot != selectedIndex))
				{
					if (cancellation.IsCancellationRequested)
					{
						return;
					}
					RefreshWindowPicture(windows[index]);
				}
				while (!cancellation.IsCancellationRequested)
				{
					cancellation.Token.WaitHandle.WaitOne(PictureRefreshMilliseconds);
					if (cancellation.IsCancellationRequested)
					{
						break;
					}
					if (!_liveThumbnailActive)
					{
						RefreshWindowPicture(windows[GetSelectedIndex()]);
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Alt+Tab ring: pictures: " + exception.Message);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Alt+Tab ring pictures";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private void RetireMissingPictures(IReadOnlyList<RingWindow> windows)
	{
		HashSet<nint> handles = windows.Select((RingWindow window) => window.Handle).ToHashSet();
		using (_cacheLock.EnterScope())
		{
			nint[] missing = _pictures.Keys.Where((nint handle) => !handles.Contains(handle)).ToArray();
			foreach (nint handle in missing)
			{
				RetirePicture(handle);
				_pictureOrder.Remove(handle);
			}
		}
	}

	private void RetirePicture(nint handle)
	{
		if (_pictures.Remove(handle, out CachedIconBitmap? picture))
		{
			_retiredPictures.Add(picture);
			_hasRetiredPictures = true;
		}
	}

	private void DisposeRetiredPictures()
	{
		if (!_hasRetiredPictures)
		{
			return;
		}
		CachedIconBitmap[] retired;
		using (_cacheLock.EnterScope())
		{
			if (_retiredPictures.Count == 0)
			{
				_hasRetiredPictures = false;
				return;
			}
			retired = _retiredPictures.ToArray();
			_retiredPictures.Clear();
			_hasRetiredPictures = false;
		}
		foreach (var picture in retired)
		{
			picture.Dispose();
		}
	}

	private void RefreshWindowPicture(RingWindow window)
	{
		if (!Win32NativeApi.IsIconic(window.Handle))
		{
			SKImage? picture = CaptureWindowImage(window.Handle, PictureMaxWidth);
			if (picture != null)
			{
				CachePicture(window.Handle, picture);
				return;
			}
		}
		string? program = window.Program;
		if (program == null)
		{
			return;
		}
		using (_cacheLock.EnterScope())
		{
			if (_appIcons.ContainsKey(program))
			{
				return;
			}
		}
		SKImage? icon = ShellIconExtractor.GetShellIcon(program, AppIconSize);
		using (_cacheLock.EnterScope())
		{
			_appIcons[program] = icon;
		}
		_picturesChanged = true;
	}

	private void CachePicture(nint handle, SKImage image)
	{
		bool cached;
		using (_cacheLock.EnterScope())
		{
			cached = _pictures.ContainsKey(handle);
		}
		if (cached && IsNearlyUniformImage(image))
		{
			image.Dispose();
			return;
		}
		CachedIconBitmap picture = new CachedIconBitmap(image);
		using (_cacheLock.EnterScope())
		{
			RetirePicture(handle);
			_pictures[handle] = picture;
			_pictureOrder.Remove(handle);
			_pictureOrder.Add(handle);
			while (_pictureOrder.Count > 16)
			{
				RetirePicture(_pictureOrder[0]);
				_pictureOrder.RemoveAt(0);
			}
		}
		_picturesChanged = true;
	}

	public void ScheduleForegroundCapture(nint windowHandle)
	{
		if (_selecting || windowHandle == 0 || windowHandle == _window.Handle)
		{
			return;
		}
		if (Win32NativeApi.IsIconic(windowHandle) || !Win32NativeApi.IsWindowVisible(windowHandle)
			|| !Win32NativeApi.GetWindowRect(windowHandle, out NativeRect bounds) || bounds.Width <= 0 || bounds.Height <= 0)
		{
			return;
		}
		if (windowHandle == _lastForegroundCaptureHandle
			&& bounds.Width == _lastForegroundCaptureWidth && bounds.Height == _lastForegroundCaptureHeight)
		{
			return;
		}
		_lastForegroundCaptureHandle = windowHandle;
		_lastForegroundCaptureWidth = bounds.Width;
		_lastForegroundCaptureHeight = bounds.Height;
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(ForegroundCaptureDelayMilliseconds);
				if (!_selecting && Win32NativeApi.GetForegroundWindow() == windowHandle && !Win32NativeApi.IsIconic(windowHandle) && Win32NativeApi.IsWindowVisible(windowHandle))
				{
					SKImage? picture = CaptureWindowImage(windowHandle, PictureMaxWidth);
					if (picture != null)
					{
						if (IsNearlyUniformImage(picture))
						{
							picture.Dispose();
						}
						else
						{
							CachePicture(windowHandle, picture);
							if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1")
							{
								AppLogger.Log("Alt+Tab ring: remembered the front window's picture");
							}
						}
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Alt+Tab ring: remembering a window: " + exception.Message);
			}
		});
	}
}
