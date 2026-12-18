using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
	private const ulong NoRedirectionBitmapStyle = 0x200000;
	private const int ThumbnailProbeMilliseconds = 150;

	private void UpdateLiveThumbnail()
	{
		if (_selecting && _visible && _windows.Count > 0 && MathF.Abs(_targetIndex - _animatedIndex) < 0.001f && SwitcherStyle != "flip")
		{
			int selectedIndex = GetSelectedIndex();
			RingWindow selectedWindow = _windows[selectedIndex];
			_cardSizes.Clear();
			for (int index = 0; index < _windows.Count; index++)
			{
				RingWindow window = _windows[index];
				_cardSizes.Add((window.Width, window.Height));
			}
			IReadOnlyList<SwitcherCard> cards = SwitcherLayout.BuildCards(SwitcherStyle, _cardSizes, _animatedIndex, _monitorBounds.Width, _monitorBounds.Height);
			bool cached;
			bool knownBlank;
			using (_cacheLock.EnterScope())
			{
				knownBlank = _blankThumbnails.Contains(selectedWindow.Handle);
				cached = _pictures.ContainsKey(selectedWindow.Handle);
			}
			bool minimizedWithPicture = cached && Win32NativeApi.IsIconic(selectedWindow.Handle);
			if (!knownBlank && !minimizedWithPicture && !IsMinimizedWithoutRedirection(selectedWindow.Handle))
			{
				SwitcherCard selectedCard = default;
				for (int index = 0; index < cards.Count; index++)
				{
					if (cards[index].Index == selectedIndex)
					{
						selectedCard = cards[index];
						break;
					}
				}
				IReadOnlyList<(float, float)> corners = selectedCard.Corners;
				if (corners != null && corners.Count == 4)
				{
					float minX = corners[0].Item1;
					float minY = corners[0].Item2;
					float maxX = minX;
					float maxY = minY;
					for (int index = 1; index < 4; index++)
					{
						float x = corners[index].Item1;
						float y = corners[index].Item2;
						minX = MathF.Min(minX, x);
						minY = MathF.Min(minY, y);
						maxX = MathF.Max(maxX, x);
						maxY = MathF.Max(maxY, y);
					}
					NativeRect bounds = new NativeRect
					{
						Left = (int)MathF.Round(minX),
						Top = (int)MathF.Round(minY),
						Right = (int)MathF.Round(maxX),
						Bottom = (int)MathF.Round(maxY)
					};
					bool wasActive = _liveThumbnail.IsRegistered() && _liveThumbnailActive;
					// The ring never crops the source itself: DWM's whole window fills the card, also for
					// minimized windows and for windows whose frame and rendered size disagree, where a
					// self-computed source rectangle leaves the picture in one corner of the card.
					if (_liveThumbnail.TryUpdateThumbnail(_window.Handle, selectedWindow.Handle, bounds,
						(byte)(255f * Math.Clamp(_opacity * selectedCard.Alpha, 0f, 1f)), cropToFrame: false))
					{
						_liveThumbnailActive = true;
						Volatile.Write(ref _liveThumbnailSource, selectedWindow.Handle);
						if (!wasActive)
						{
							ScheduleThumbnailProbe(selectedWindow.Handle, bounds);
							if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1")
							{
								AppLogger.Log($"Alt+Tab ring: live picture of {Path.GetFileName(selectedWindow.Program ?? "?")} (minimized {Win32NativeApi.IsIconic(selectedWindow.Handle)}, ex 0x{(long)Win32NativeApi.GetWindowLongPtr(selectedWindow.Handle, -20):X})");
							}
						}
						return;
					}
				}
			}
		}
		if (_liveThumbnail.IsRegistered())
		{
			_liveThumbnail.ReleaseThumbnail();
		}
		_liveThumbnailActive = false;
	}

	private static bool IsMinimizedWithoutRedirection(nint window)
	{
		if (Win32NativeApi.IsIconic(window))
		{
			return ((ulong)Win32NativeApi.GetWindowLongPtr(window, -20) & NoRedirectionBitmapStyle) != 0;
		}
		return false;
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
