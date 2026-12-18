using System;
using System.Globalization;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Connectivity;

internal sealed class KeyboardLayoutTracker
{
	private const double LoadedLayoutsRefreshSeconds = 30.0;
	private const double InputModeCachePollSeconds = 0.05;

	private readonly Func<nint> _getForegroundWindow;
	private long[] _loadedLayouts = Array.Empty<long>();
	private ((long Keyboard, string Language) Key, string Text)? _nameCache;
	private long _layoutId;
	private bool _showInputRegion = true;
	private bool? _inputChineseMode;
	private double _layoutCheckedAt = double.NegativeInfinity;
	private double _nextLayoutsRefreshAt = double.NegativeInfinity;
	private double _nextModeCheckAt = double.NegativeInfinity;
	private bool _isMicrosoftPinyin;

	internal KeyboardLayoutTracker(Func<nint> getForegroundWindow)
	{
		_getForegroundWindow = getForegroundWindow;
	}

	internal (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) Poll(double nowSeconds, bool inputLanguageEnabled)
	{
		if (!inputLanguageEnabled)
		{
			if (_layoutCheckedAt != double.NegativeInfinity || _layoutId != 0 ||
				_showInputRegion != true || _inputChineseMode != null ||
				_nextLayoutsRefreshAt != double.NegativeInfinity || _isMicrosoftPinyin)
			{
				_layoutCheckedAt = double.NegativeInfinity;
				_nextLayoutsRefreshAt = double.NegativeInfinity;
				_nextModeCheckAt = double.NegativeInfinity;
				_layoutId = 0;
				_showInputRegion = true;
				_inputChineseMode = null;
				_isMicrosoftPinyin = false;
			}
			return (0L, null, false, true);
		}
		if (nowSeconds - _layoutCheckedAt >= 0.25)
		{
			_layoutCheckedAt = nowSeconds;
			if (nowSeconds >= _nextLayoutsRefreshAt)
			{
				_nextLayoutsRefreshAt = nowSeconds + LoadedLayoutsRefreshSeconds;
				_loadedLayouts = KeyboardLayoutService.GetLoadedLayouts();
			}
			_layoutId = KeyboardLayoutService.PollWindowLayout(
				_loadedLayouts.Length, _getForegroundWindow(), _layoutId);
			_showInputRegion = LanguageTag.HasRegionDistinction(_layoutId, _loadedLayouts);
			_nextModeCheckAt = nowSeconds;
		}

		// Only the Windows poll is throttled. Pick up a completed IME read shortly after it starts.
		if (nowSeconds >= _nextModeCheckAt)
		{
			_nextModeCheckAt = nowSeconds + InputModeCachePollSeconds;
			(_inputChineseMode, _isMicrosoftPinyin) = KeyboardLayoutService.GetCachedInputMode(_layoutId);
		}
		return (_layoutId, _inputChineseMode, _isMicrosoftPinyin, _showInputRegion);
	}

	internal string? LayoutName
	{
		get
		{
			if (_layoutId == 0L) return null;
			var cacheKey = (_layoutId, GlimbarLocalization.CurrentLanguage.Code);
			if (_nameCache is { } cachedLayout && cachedLayout.Key == cacheKey)
				return cachedLayout.Text;
			string languageName;
			try
			{
				languageName = GetCultureDisplayName(CultureInfo.GetCultureInfo((int)(_layoutId & 0xFFFF)));
			}
			catch (CultureNotFoundException)
			{
				languageName = GlimbarLocalization.Translate("Input language");
			}
			_nameCache = (cacheKey, languageName);
			return languageName;
		}
	}

	internal void Cycle(bool modeClicked, nint foregroundWindow)
	{
		long[] layouts = KeyboardLayoutService.GetLoadedLayouts();
		if (foregroundWindow != 0 && (modeClicked || layouts.Length == 1)
			&& LanguageTag.IsSimplifiedChineseLayout(KeyboardLayoutService.GetWindowLayout(foregroundWindow)))
		{
			if (KeyboardLayoutService.TryToggleChineseInputMode(foregroundWindow))
				InvalidatePolling();
			return;
		}
		if (foregroundWindow != 0 && layouts.Length >= 2)
		{
			long currentLayoutId = KeyboardLayoutService.GetWindowLayout(foregroundWindow);
			long nextLayoutId = LanguageTag.NextId(layouts, currentLayoutId);
			bool requestSent = KeyboardLayoutService.TryRequestLayoutChange(foregroundWindow, nextLayoutId);
			InvalidatePolling();
			AppLogger.Log($"Taskbar: input language 0x{currentLayoutId:X8} -> 0x{nextLayoutId:X8} for {TaskbarActivator.GetProcessName(foregroundWindow)}{(requestSent ? "" : " (not sent)")}");
		}
	}

	private void InvalidatePolling()
	{
		_layoutCheckedAt = double.NegativeInfinity;
		_nextLayoutsRefreshAt = double.NegativeInfinity;
	}

	private static string GetCultureDisplayName(CultureInfo culture)
	{
		CultureInfo currentUICulture = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(GlimbarLocalization.CurrentLanguage.Code);
			return culture.DisplayName;
		}
		catch (CultureNotFoundException)
		{
			return culture.DisplayName;
		}
		finally
		{
			CultureInfo.CurrentUICulture = currentUICulture;
		}
	}
}
