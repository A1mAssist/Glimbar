using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class PopupService
{
	private readonly IPopupServices _services;
	private IconFlyoutWindow? _iconFlyout;
	private volatile IconFlyoutDrag? _iconFlyoutDrag;

	public PopupService(IPopupServices services)
	{
		_services = services;
	}

	public void ShowIconFlyout(AppSettings settings, IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons, double scale, (int Left, int Top, int Right, int Bottom) bar, (int Left, int Top, int Right, int Bottom) opener, nint ownerHwnd, OpenTiming openTiming, Action<FlyoutPress> onPress, Action onClosed, Action<FlyoutDragEvent>? onDrag = null, Action<FlyoutHover>? onHover = null)
	{
		long startedAt = Environment.TickCount64;
		StallWatchdog watchdog = StallWatchdog.WatchOperation($"the {kind} pop-up");
		StallWatchdog.ApplyTestDelayOnce();
		IconFlyoutWindow? existingFlyout = _iconFlyout;
		if (existingFlyout != null)
		{
			existingFlyout.Close();
		}
		if (icons.Count == 0)
		{
			watchdog.Dispose();
			onClosed();
			return;
		}
		_services.ApplyThemeSettings(settings);
		bool animate = !SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		var flyout = new IconFlyoutWindow(_services, this, kind, icons, scale, bar, opener, animate,
			openTiming, startedAt, watchdog, onPress, onClosed, onDrag, onHover);
		_iconFlyout = flyout;
		flyout.Show(ownerHwnd);
	}

	public void UpdateIconFlyout(IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons)
	{
		if (_iconFlyout is { } flyout && flyout.Kind == kind)
		{
			flyout.Update(icons);
		}
	}

	internal void ReanchorTrayFlyout((int Left, int Top, int Right, int Bottom) bar,
		(int Left, int Top, int Right, int Bottom) opener)
	{
		if (_iconFlyout is { Kind: IconFlyoutKind.TrayIcons } flyout) flyout.Reanchor(bar, opener);
	}

	public void ArmTrayIconMenuGuard(int processId)
	{
		_iconFlyout?.ArmTrayIconMenuGuard(processId);
	}

	public void DisarmTrayIconMenuGuard()
	{
		_iconFlyout?.DisarmTrayIconMenuGuard();
	}

	public void CloseIconFlyout()
	{
		_iconFlyout?.Close();
	}

	public void BeginExternalDrag(string key) => UiDispatcher.Post(() => _iconFlyoutDrag?.BeginExternal(key));

	public void UpdateExternalDrag(string key, PixelPoint point) => UiDispatcher.Post(() => _iconFlyoutDrag?.UpdateExternal(key, point));

	public void EndExternal() => UiDispatcher.Post(() => _iconFlyoutDrag?.ResetExternal());

	public FlyoutDropResult Resolve(string key, PixelPoint point)
	{
		IconFlyoutDrag? drag = _iconFlyoutDrag;
		if (drag == null) return default;
		try
		{
			return UiDispatcher.Dispatcher.CheckAccess() ? drag.ResolveExternal(key, point)
				: UiDispatcher.Dispatcher.Invoke(() => drag.ResolveExternal(key, point));
		}
		catch (Exception exception) when (exception is InvalidOperationException or System.Threading.Tasks.TaskCanceledException)
		{
			return default;
		}
	}

	internal void SetIconFlyoutDrag(IconFlyoutWindow flyout, IconFlyoutDrag? drag)
	{
		if (ReferenceEquals(_iconFlyout, flyout))
			_iconFlyoutDrag = drag;
	}

	internal void OnIconFlyoutClosed(IconFlyoutWindow flyout)
	{
		if (!ReferenceEquals(_iconFlyout, flyout))
			return;
		_iconFlyout = null;
		IconFlyoutDrag? drag = _iconFlyoutDrag;
		drag?.Close();
		if (ReferenceEquals(_iconFlyoutDrag, drag))
			_iconFlyoutDrag = null;
	}
}
