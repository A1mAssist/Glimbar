using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using static Glimbar.App.Features.Taskbar.TrayCardView;

namespace Glimbar.App.Features.Taskbar;

internal enum TrayCardKind
{
	Notifications,
	Calendar,
	Input,
	Sound,
	Battery,
	Network,
	Bluetooth,
	ControlCenter,
	Desktop
}

internal sealed partial class TrayCardCoordinator(TaskbarOverlayCoordinator overlays, AudioCoordinator audioService, DeviceConnectivityCoordinator devices, PowerCoordinator power, DisplayBrightnessController brightness, CalendarSubscriptionService calendar, NotificationCoordinator notices, Func<bool> reduceMotion, Func<bool> notificationsEnabled)
{
	internal int ToastCount => _toastCount;
	internal bool FreshToast => _freshToast;
	internal NotificationCoordinator Notifications => notices;

	private int _toastCount;
	private bool _freshToast;
	private long _latestToast;
	private bool _bellInitialized;
	private void SetBell(int count, long newest)
	{
		bool fresh = TrayCardPolicy.Highlight(count, _bellInitialized, _freshToast, newest, _latestToast, _trayCard != null && _cardKind == TrayCardKind.Notifications);
		_bellInitialized = true;
		_latestToast = Math.Max(newest, _latestToast);
		if (count == _toastCount && fresh == _freshToast)
			return;
		_toastCount = count;
		_freshToast = fresh;
		foreach (var bar in overlays.GetTaskbarOverlays())
			bar.NeedsRedraw = true;
	}

	internal void CheckBell(double now)
	{
		_menu?.CheckDismiss(now);
		if (!notificationsEnabled())
		{
			if (_trayCard != null && _cardKind == TrayCardKind.Notifications)
				Close();
			if (_toastCount != 0)
				SetBell(0, 0);
			_bellInitialized = false;
			return;
		}

		if (_trayCard != null && _cardKind == TrayCardKind.Notifications)
			return;
		SetBell(notices.WindowsNotificationCount, notices.WindowsNotificationNewestTicks);
	}

	internal bool NotificationsEnabled => notificationsEnabled();
	private readonly WindowIconService _icons = new();
	private Window? _trayCard;
	private TrayCardKind _cardKind;
	private TaskbarOverlayController? _cardBar;
	private MenuBarCardWindow? _menu;

	internal bool IsOpenOn(TaskbarOverlayController bar) => _menu == null && _trayCard != null && _cardBar == bar;
	internal void Close() => _trayCard?.Close();
	internal SKRectI? MenuBarAnchor => _menu?.Anchor;
	internal bool MenuBarCardOpen => MenuBarAnchor.HasValue;
	internal bool DesktopMenuOpen => _cardKind == TrayCardKind.Desktop && MenuBarCardOpen;
	internal void CloseMenuBarCard() => _menu?.Dismiss();
	internal void RefreshMenuCaptureExclusion() => _menu?.RefreshCaptureExclusion();
	internal void UpdateMenuBarAnchor(SKRectI? slot, NativeRect? island) => _menu?.Reanchor(slot, island);

	private ThemePalette BarTheme => overlays.ActiveOverlay?.TaskbarRenderer.Theme ?? ThemePalette.Resolve(ThemePalette.DefaultSurfaceKey, ThemePalette.DefaultAccentKey);

	private MenuBarCardWindow NewMenu(SKRectI slot)
	{
		Close();
		return _menu = new MenuBarCardWindow(NewWindow(true), slot, reduceMotion, () => _cardBar?.TaskbarRenderer.MenuHighContrast == true);
	}

	internal void ShowDesktopMenu(SKRectI slot, IReadOnlyList<TrayMenuItem> items, AppSettings settings, Action<int> select)
	{
		if (MenuBarAnchor == slot) { CloseMenuBarCard(); return; }
		var menu = NewMenu(slot);
		_cardKind = TrayCardKind.Desktop;
		_trayCard!.Title = GlimbarLocalization.Translate("Start");
		var theme = overlays.MenuCardTheme(slot) ?? BarTheme;
		var view = new TrayCardView(theme, _cardKind, _icons, CloseMenuBarCard);
		view.DesktopMenu(items, !reduceMotion() && SystemParameters.ClientAreaAnimation, settings.WindowTextSize, select);
		menu.Show(slot, theme, view, Glimbar.Core.Media.Lyrics.AnimationSpeed.GetMultiplier(settings.AnimationSpeed));
	}

	internal void ShowMenuBarCard(SKRectI slot, TrayCardKind kind, bool hover = false, float animationSpeed = 1f)
	{
		if (hover && (_cardKind == TrayCardKind.Desktop || !MenuBarCardOpen || _trayCard!.IsMouseCaptureWithin)) return;
		if (_cardKind == kind && MenuBarAnchor == slot)
		{
			if (!hover) CloseMenuBarCard();
			return;
		}

		var menu = _menu == null || _cardKind == TrayCardKind.Desktop || !_menu.OnSameDisplay(slot) ? NewMenu(slot) : _menu;
		var theme = menu.Theme ?? overlays.MenuCardTheme(slot) ?? BarTheme;
		var view = _cardKind == kind && menu.Theme == theme ? menu.View : null;
		menu.Show(slot, theme, view ?? CreateView(kind, slot, theme, true, animationSpeed), animationSpeed);
	}

	internal void ShowTrayCard(SKRectI slot, TrayCardKind kind)
	{
		var bar = overlays.ActiveOverlay;
		bool toggleOff = _trayCard != null && _menu == null && _cardKind == kind && _cardBar == bar;
		Close();
		if (toggleOff) return;
		var w = NewWindow(false);
		var view = CreateView(kind, slot, BarTheme, false);
		w.Content = view;
		w.Closed += (_, _) => view.Release();
		AttachPlacement(w, view, bar, slot, kind switch { TrayCardKind.ControlCenter => 565, TrayCardKind.Calendar => 575, _ => 380 });
		w.Show();
		w.Activate();
	}

	private Window NewWindow(bool menu)
	{
		var w = new Window
		{
			ShowActivated = !menu,
			ShowInTaskbar = false,
			WindowStyle = WindowStyle.None,
			AllowsTransparency = true,
			Background = Brushes.Transparent,
			Topmost = true,
			ResizeMode = ResizeMode.NoResize,
			WindowStartupLocation = WindowStartupLocation.Manual,
			SizeToContent = menu ? SizeToContent.Manual : SizeToContent.Height,
			Width = 352,
			SnapsToDevicePixels = true,
			UseLayoutRounding = true
		};
		_trayCard = w;
		_cardBar = overlays.ActiveOverlay;
		w.PreviewKeyDown += (_, e) =>
		{
			if (e.Key != Key.Escape) return;
			e.Handled = true;
			if (menu) CloseMenuBarCard(); else w.Close();
		};
		w.Closed += (_, _) =>
		{
			_trayCard = null;
			_cardBar = null;
			_menu = null;
		};
		return w;
	}

	private TrayCardView CreateView(TrayCardKind kind, SKRectI slot, ThemePalette theme, bool menu, float animationSpeed = 1f)
	{
		_cardKind = kind;
		if (kind == TrayCardKind.Notifications && _freshToast)
		{
			_freshToast = false;
			foreach (var b in overlays.GetTaskbarOverlays()) b.NeedsRedraw = true;
		}

		_trayCard!.Title = kind switch
		{
			TrayCardKind.ControlCenter => L("控制中心", "Control Center"),
			TrayCardKind.Input => GlimbarLocalization.Translate("Input language"),
			TrayCardKind.Sound => L("声音", "Sound"),
			TrayCardKind.Network => L("网络", "Network"),
			TrayCardKind.Bluetooth => L("蓝牙", "Bluetooth"),
			TrayCardKind.Battery => L("电池", "Battery"),
			TrayCardKind.Calendar => L("日历", "Calendar"),
			_ => L("通知中心", "Notifications")
		};
		var view = new TrayCardView(theme, kind, _icons, menu ? CloseMenuBarCard : Close, menu);
		var glide = AttachScrolling(view, kind switch { TrayCardKind.Calendar => 48, TrayCardKind.Notifications => 64, _ => 38 });
		var timer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(kind switch { TrayCardKind.Calendar => 30, TrayCardKind.Sound => .2, _ => .25 })
		};
		view.Released += timer.Stop;
		try
		{
			switch (kind)
			{
				case TrayCardKind.Calendar:
					void OpenNotifications()
					{
						if (NotificationsEnabled && _menu?.Anchor is { } clock)
							ShowMenuBarCard(clock, TrayCardKind.Notifications, animationSpeed: animationSpeed);
					}
					view.BuildCalendar(DateTime.Today, day => Task.Run(() => ReadAgenda(day)), timer, glide,
						menu && NotificationsEnabled ? OpenNotifications : null);
					break;
				case TrayCardKind.Input: view.BuildInput(overlays); break;
				case TrayCardKind.Sound: view.BuildSound(audioService, timer, reduceMotion); break;
				case TrayCardKind.Battery: view.BuildBattery(power); break;
				case TrayCardKind.Bluetooth: view.BuildBluetooth(devices); break;
				case TrayCardKind.Network: view.BuildNetwork(timer, devices, overlays.NetworkStatusMonitor?.Snapshot.Kind == NetworkKind.Ethernet); break;
				case TrayCardKind.ControlCenter: view.BuildControlCenter(timer, slot, devices, brightness, audioService, reduceMotion); break;
				case TrayCardKind.Notifications: view.BuildNotifications(notices); break;
			}
			if (kind is TrayCardKind.Calendar or TrayCardKind.Sound or TrayCardKind.Network or TrayCardKind.ControlCenter) timer.Start();
			return view;
		}
		catch
		{
			view.Release();
			Close();
			throw;
		}
	}
}
