using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class CaptureExclusionState
{
	private static readonly object _gate = new object();

	private static readonly HashSet<nint> _excludedWindows = new HashSet<nint>();

	private static volatile bool _hideFromCaptures;

	private static volatile bool _screenshotActive;

	private static volatile bool _cardRecorderActive;

	public static bool IsHideFromCapturesEnabled()
	{
		return _hideFromCaptures;
	}

	public static bool SetHideFromCaptures(bool hideFromCaptures)
	{
		if (_hideFromCaptures == hideFromCaptures)
		{
			return false;
		}
		_hideFromCaptures = hideFromCaptures;
		return true;
	}

	public static void SetWindowExclusion(nint hwnd, bool exclude)
	{
		if (hwnd == 0)
		{
			return;
		}
		lock (_gate)
		{
			if (exclude)
			{
				_excludedWindows.Add(hwnd);
			}
			else
			{
				_excludedWindows.Remove(hwnd);
			}
		}
		ApplyWindowDisplayAffinity(hwnd);
	}

	public static bool IsScreenshotActive()
	{
		return _screenshotActive;
	}

	public static bool SetScreenshotActive(bool screenshotActive)
	{
		if (_screenshotActive == screenshotActive)
		{
			return false;
		}
		_screenshotActive = screenshotActive;
		return true;
	}

	public static bool IsCardRecorderActive()
	{
		return _cardRecorderActive;
	}

	public static bool SetCardRecorderActive(bool cardRecorderActive)
	{
		if (_cardRecorderActive == cardRecorderActive)
		{
			return false;
		}
		_cardRecorderActive = cardRecorderActive;
		return true;
	}

	public static void ApplyWindowDisplayAffinity(nint hwnd)
	{
		if (hwnd != 0)
		{
			bool isListedForExclusion;
			lock (_gate)
			{
				isListedForExclusion = _excludedWindows.Contains(hwnd);
			}
			bool applyWindowExclusion = isListedForExclusion && !WindowCaptureService.IsWindowCaptureEnabled() && !_screenshotActive && !_cardRecorderActive;
			uint requestedAffinity = ((_hideFromCaptures | applyWindowExclusion) ? 17u : 0u);
			if (!Win32NativeApi.GetWindowDisplayAffinity(hwnd, out uint currentAffinity) || currentAffinity != requestedAffinity)
			{
				Win32NativeApi.SetWindowDisplayAffinity(hwnd, requestedAffinity);
			}
		}
	}

	public static void RefreshExcludedWindowAffinities()
	{
		nint[] array;
		lock (_gate)
		{
			array = _excludedWindows.ToArray();
		}
		nint[] windowsToUpdate = array;
		for (int index = 0; index < windowsToUpdate.Length; index++)
		{
			ApplyWindowDisplayAffinity(windowsToUpdate[index]);
		}
	}

	public static void UnregisterWindow(nint hwnd)
	{
		lock (_gate)
		{
			_excludedWindows.Remove(hwnd);
		}
	}
}
