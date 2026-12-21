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
	private ((long Keyboard, bool IsPinyin, string Language) Key, string Text)? _imeNameCache;
	private long _layoutId;
	private bool _showInputRegion = true;
	private bool? _inputChineseMode;
	private bool _modeFresh;
	private nint _targetWindow;
	private nint _foregroundWindow;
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
			return (0L, null, false, true);
		var snapshot = PollCore(nowSeconds);
		return (snapshot.Layout, snapshot.ChineseMode, snapshot.IsMicrosoftPinyin, snapshot.ShowInputRegion);
	}

	// The switch capsule keeps tracking even when the taskbar's own indicator is off.
	internal (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion, nint Window, bool ModeFresh, nint ForegroundWindow) PollForHud(double nowSeconds) =>
		PollCore(nowSeconds);

	internal void InvalidateFromEvent()
	{
		_layoutCheckedAt = double.NegativeInfinity;
		_nextModeCheckAt = double.NegativeInfinity;
	}

	private (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion, nint Window, bool ModeFresh, nint ForegroundWindow) PollCore(double nowSeconds)
	{
		if (nowSeconds - _layoutCheckedAt >= 0.25)
		{
			_layoutCheckedAt = nowSeconds;
			if (nowSeconds >= _nextLayoutsRefreshAt)
			{
				_nextLayoutsRefreshAt = nowSeconds + LoadedLayoutsRefreshSeconds;
				_loadedLayouts = KeyboardLayoutService.GetLoadedLayouts();
			}
			nint foregroundWindow = _getForegroundWindow();
			_foregroundWindow = foregroundWindow;
			_layoutId = KeyboardLayoutService.PollWindowLayout(
				_loadedLayouts.Length, foregroundWindow, _layoutId);
			_showInputRegion = LanguageTag.HasRegionDistinction(_layoutId, _loadedLayouts);
			_nextModeCheckAt = nowSeconds;
		}

		// Only the Windows poll is throttled. Pick up a completed IME read shortly after it starts.
		if (nowSeconds >= _nextModeCheckAt)
		{
			_nextModeCheckAt = nowSeconds + InputModeCachePollSeconds;
			(_inputChineseMode, _isMicrosoftPinyin, _modeFresh, _targetWindow) = KeyboardLayoutService.GetCachedInputMode(_layoutId);
		}
		return (_layoutId, _inputChineseMode, _isMicrosoftPinyin, _showInputRegion, _targetWindow, _modeFresh, _foregroundWindow);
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

	internal string? InputMethodName
	{
		get
		{
			if (_layoutId == 0L) return null;
			var cacheKey = (_layoutId, _isMicrosoftPinyin, GlimbarLocalization.CurrentLanguage.Code);
			if (_imeNameCache is { } cached && cached.Key == cacheKey)
				return cached.Text;
			string text;
			string description = KeyboardLayoutService.GetLayoutDescription(_layoutId);
			if (LanguageTag.IsSimplifiedChineseLayout(_layoutId))
			{
				if (_isMicrosoftPinyin || KeyboardLayoutService.IsMicrosoftPinyinDescription(description))
					text = GlimbarLocalization.Translate("Microsoft Pinyin");
				else
					text = description.Length > 0 ? description : LayoutName ?? "";
			}
			else
				text = LayoutName ?? "";
			_imeNameCache = (cacheKey, text);
			return text;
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
