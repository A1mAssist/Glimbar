using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController
{
	private readonly DwmThumbnailSession _liveThumbnail;
	private volatile bool _liveThumbnailActive;
	private nint _liveThumbnailSource;
	private readonly HashSet<nint> _blankThumbnails;
	private const int ThumbnailProbeMilliseconds = 150;

	private IReadOnlyList<SwitcherCard>? TryLayoutLiveThumbnail(int selected)
	{
		var window = _windows[selected];
		nint handle = window.Handle;
		bool minimized = Win32NativeApi.IsIconic(handle);
		if (minimized && (_framePictures.ContainsKey(handle) || MonitorWorkAreaQuery.IsMinimizedOffscreen(handle)))
			return null;
		if (!_liveThumbnail.TryGetSourceSize(_window.Handle, handle, out int width, out int height))
			return null;

		var snapshotSize = _cardSizes[selected];
		_cardSizes[selected] = FitCardSize(window, width, height);
		var cards = BuildCards();
		// Only a settled ring/fan has an axis-aligned live card. Keep the whole DWM surface.
		var card = cards[^1];
		var bounds = LiveThumbnailBounds(card);
		byte opacity = (byte)(255f * Math.Clamp(_opacity * card.Alpha, 0f, 1f));
		if (card.Index != selected || !_liveThumbnail.TryUpdateThumbnail(_window.Handle, handle, bounds,
			opacity, minimized, cropToFrame: false))
		{
			_cardSizes[selected] = snapshotSize;
			return null;
		}

		bool changed = !_liveThumbnailActive || Volatile.Read(ref _liveThumbnailSource) != handle;
		Volatile.Write(ref _liveThumbnailSource, handle);
		_liveThumbnailActive = true;
		if (changed)
		{
			ScheduleThumbnailProbe(handle, bounds);
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1")
				AppLogger.Log($"Alt+Tab ring: live picture of {Path.GetFileName(window.Program ?? "?")} (minimized {minimized}, source {width}x{height}, destination {bounds.Width}x{bounds.Height})");
		}
		return cards;
	}

	internal static NativeRect LiveThumbnailBounds(SwitcherCard card)
	{
		var (x, y) = card.Corners[0];
		var (right, bottom) = card.Corners[2];
		int left = (int)MathF.Round(x), top = (int)MathF.Round(y);
		return new NativeRect
		{
			Left = left, Top = top,
			Right = left + Math.Max(1, (int)MathF.Round(right - x)),
			Bottom = top + Math.Max(1, (int)MathF.Round(bottom - y))
		};
	}

	private void ScheduleThumbnailProbe(nint window, NativeRect bounds)
	{
		if (Win32NativeApi.GetWindowDisplayAffinity(_window.Handle, out uint affinity) && affinity != 0)
		{
			return;
		}
		int monitorLeft = _monitorBounds.Left;
		int monitorTop = _monitorBounds.Top;
		int inset = (int)MathF.Ceiling(4f * _dpiScale);
		SKRectI region = SKRectI.Create(monitorLeft + bounds.Left + inset, monitorTop + bounds.Top + inset, bounds.Right - bounds.Left - 2 * inset, bounds.Bottom - bounds.Top - 2 * inset);
		if (region.Width < 16 || region.Height < 16)
		{
			return;
		}
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(ThumbnailProbeMilliseconds);
				if (_liveThumbnailActive && _selecting && Volatile.Read(in _liveThumbnailSource) == window)
				{
					SKImage? picture = CaptureScreenRegion(region);
					if (picture != null)
					{
						if (IsNearlyUniformImage(picture))
						{
							picture.Dispose();
							using (_cacheLock.EnterScope())
							{
								_blankThumbnails.Add(window);
							}
							SetNeedsRedraw(true);
						}
						else
						{
							bool cached;
							using (_cacheLock.EnterScope())
							{
								cached = _pictures.ContainsKey(window);
							}
							if (cached)
							{
								picture.Dispose();
							}
							else
							{
								CachePicture(window, picture);
							}
						}
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Alt+Tab ring: a picture from the screen: " + exception.Message);
			}
		});
	}
}
