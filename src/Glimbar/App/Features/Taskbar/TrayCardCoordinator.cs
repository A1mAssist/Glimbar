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
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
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

internal sealed partial class TrayCardCoordinator(TaskbarOverlayCoordinator overlays, AudioCoordinator audioService, DeviceConnectivityCoordinator devices, PowerCoordinator power, DisplayBrightnessController brightness, CalendarSubscriptionService calendar, NotificationCoordinator notices, Func<bool> reduceMotion, Func<bool> notificationsEnabled, Action openNotificationSettings)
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
		bool fresh = TrayCardPolicy.Highlight(count, _bellInitialized, _freshToast, newest, _latestToast, _menu?.Anchor != null && _cardKind == TrayCardKind.Notifications);
		_bellInitialized = true;
		_latestToast = Math.Max(newest, _latestToast);
		if (count == _toastCount && fresh == _freshToast)
			return;
		_toastCount = count;
		_freshToast = fresh;
		foreach (var bar in overlays.GetTaskbarOverlays())
			bar.NeedsRedraw = true;
	}

	internal void CheckBell(double now, AppSettings settings)
	{
		if (_taskbarOpener.HasValue) UpdateTaskbarAnchor(settings);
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

		var entries = notices.CenterEntries;
		SetBell(entries.Count, entries.Count == 0 ? 0 : entries[0].UtcTicks);
	}

	internal bool NotificationsEnabled => notificationsEnabled();
	private readonly WindowIconService _icons = new();
	private Window? _trayCard;
	private TrayCardKind _cardKind;
	private TaskbarOverlayController? _cardBar;
	private MenuBarCardWindow? _menu;
	private (TaskbarSlotKind Slot, QuickPart Part)? _taskbarOpener;

	internal bool IsOpenOn(TaskbarOverlayController bar) => _taskbarOpener.HasValue && _menu?.Anchor != null && _cardBar == bar;
	internal void Close() => _trayCard?.Close();
	internal SKRectI? MenuBarAnchor => _taskbarOpener.HasValue ? null : _menu?.Anchor;
	internal bool MenuBarCardOpen => MenuBarAnchor.HasValue;
	internal bool DesktopMenuOpen => _cardKind == TrayCardKind.Desktop && MenuBarCardOpen;
	internal void CloseMenuBarCard() => _menu?.Dismiss();
	internal void RefreshMenuCaptureExclusion() => _menu?.RefreshCaptureExclusion();
	internal void UpdateMenuBarAnchor(SKRectI? slot, NativeRect? island)
	{
		if (!_taskbarOpener.HasValue) _menu?.Reanchor(slot, island);
	}

	private ThemePalette BarTheme => overlays.ActiveOverlay?.PanelTheme ?? ThemePalette.Resolve(ThemePalette.DefaultSurfaceKey, ThemePalette.DefaultAccentKey);

	private MenuBarCardWindow NewMenu(SKRectI slot, IslandSide side = IslandSide.Top)
	{
		if (_menu is { Anchor: null, View: null } && _menu.Side == side && _menu.OnSameDisplay(slot))
		{
			_taskbarOpener = null;
			_cardBar = overlays.ActiveOverlay;
			return _menu;
		}
		Close();
		return _menu = new MenuBarCardWindow(NewWindow(), slot, reduceMotion,
			() => _taskbarOpener.HasValue ? overlays.TaskbarPanelHighContrast : _cardBar?.TaskbarRenderer.MenuHighContrast == true, side)
		{
			IsSiblingOpener = side == IslandSide.Top ? null : IsTaskbarOpener
		};
	}

	private bool IsTaskbarOpener(int x, int y) => _cardBar is { } bar && (
		bar.FindSlotBounds(TaskbarSlotKind.Quick)?.Contains(x, y) == true ||
		bar.FindSlotBounds(TaskbarSlotKind.Clock)?.Contains(x, y) == true ||
		NotificationsEnabled && bar.FindSlotBounds(TaskbarSlotKind.Bell)?.Contains(x, y) == true);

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

		var menu = _taskbarOpener.HasValue || _menu == null || _cardKind == TrayCardKind.Desktop || !_menu.OnSameDisplay(slot) ? NewMenu(slot) : _menu;
		var theme = menu.Theme ?? overlays.MenuCardTheme(slot) ?? BarTheme;
		ShowPage(menu, slot, kind, theme, animationSpeed);
	}

	internal static TrayCardKind? TaskbarCard(AppSettings settings, TaskbarButton button, TaskbarSlotKind slot, QuickPart part)
	{
		if (button != TaskbarButton.Left || !settings.CustomTaskbar || settings.MacMenuBar || settings.TaskbarPanelStyle != "glimbar") return null;
		return slot switch
		{
			TaskbarSlotKind.Quick when part == QuickPart.Network => TrayCardKind.ControlCenter,
			TaskbarSlotKind.Quick when part == QuickPart.Volume => TrayCardKind.Sound,
			TaskbarSlotKind.Quick when part == QuickPart.Battery => TrayCardKind.Battery,
			TaskbarSlotKind.Clock => TrayCardKind.Calendar,
			TaskbarSlotKind.Bell when settings.UsesTaskbarNotificationFeed => TrayCardKind.Notifications,
			_ => null
		};
	}

	internal bool TryShowTaskbarCard(AppSettings settings, TaskbarPress press, QuickPart part = default)
	{
		if (press.Down || TaskbarCard(settings, press.Button, press.Slot.Kind, part) is not { } kind || overlays.ActiveOverlay is not { } bar)
			return false;
		var opener = (press.Slot.Kind, part);
		if (IsOpenOn(bar) && _taskbarOpener == opener)
		{
			_menu!.Dismiss();
			return true;
		}
		var slot = TaskbarAnchor(settings, bar, press.SlotOnScreen, opener);
		var menu = _taskbarOpener.HasValue && _cardBar == bar && _menu?.OnSameDisplay(slot) == true ? _menu : NewMenu(slot, bar.IslandSide);
		_taskbarOpener = opener;
		ShowPage(menu, slot, kind, bar.PanelTheme, Glimbar.Core.Media.Lyrics.AnimationSpeed.GetMultiplier(settings.AnimationSpeed));
		return true;
	}

	private void UpdateTaskbarAnchor(AppSettings settings)
	{
		if (_taskbarOpener is not { } opener || _cardBar is not { } bar || _menu?.Anchor == null) return;
		if (TaskbarCard(settings, TaskbarButton.Left, opener.Slot, opener.Part) == null || _menu.Theme != bar.PanelTheme ||
			bar.FindSlotBounds(opener.Slot) is not { } bounds || opener.Part == QuickPart.Battery && overlays.Scene?.Quick.HasBattery != true)
		{
			Close();
			return;
		}
		_menu.Reanchor(TaskbarAnchor(settings, bar, bounds, opener), null);
	}

	private SKRectI TaskbarAnchor(AppSettings settings, TaskbarOverlayController bar, SKRectI slot, (TaskbarSlotKind Slot, QuickPart Part) opener)
	{
		if (opener.Slot == TaskbarSlotKind.Quick)
			slot = QuickAnchor(slot, opener.Part, bar.IsVertical(), overlays.Scene?.Quick.HasBattery == true);
		int lift = settings.TaskbarTrayDock ? bar.GetExpandedThicknessPixels() - bar.GetStripThicknessPixels() : 0;
		switch (bar.IslandSide)
		{
			case IslandSide.Left: slot.Right += lift; break;
			case IslandSide.Right: slot.Left -= lift; break;
			default: slot.Top -= lift; break;
		}
		return slot;
	}

	// Use the same half-gap boundaries as HitTestPart, including padding and the
	// battery label. Pressing anywhere in the opener must toggle, not reopen it.
	internal static SKRectI QuickAnchor(SKRectI slot, QuickPart part, bool vertical, bool hasBattery)
	{
		var geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();
		int extent = vertical ? slot.Height : slot.Width;
		float scale = extent / geometry.GetStatusWidth(hasBattery);
		int Start(int index) => (int)Math.Ceiling((geometry.GetGlyphOffset(index) - geometry.Gap / 2) * scale);
		int start = part == QuickPart.Network ? 0 : Start((int)part);
		int end = part == (hasBattery ? QuickPart.Battery : QuickPart.Volume) ? extent : Start((int)part + 1);
		return vertical ? new(slot.Left, slot.Top + start, slot.Right, slot.Top + end)
			: new(slot.Left + start, slot.Top, slot.Left + end, slot.Bottom);
	}

	private void ShowPage(MenuBarCardWindow menu, SKRectI slot, TrayCardKind kind, ThemePalette theme, float animationSpeed)
	{
		var view = _cardKind == kind && menu.Theme == theme ? menu.View : null;
		menu.Show(slot, theme, view ?? CreateView(kind, slot, theme, animationSpeed), animationSpeed);
	}

	private Window NewWindow()
	{
		var w = new Window
		{
			ShowActivated = false,
			ShowInTaskbar = false,
			WindowStyle = WindowStyle.None,
			AllowsTransparency = true,
			Background = Brushes.Transparent,
			Topmost = true,
			ResizeMode = ResizeMode.NoResize,
			WindowStartupLocation = WindowStartupLocation.Manual,
			SizeToContent = SizeToContent.Manual,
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
			_menu?.Dismiss();
		};
		w.Closed += (_, _) =>
		{
			_trayCard = null;
			_cardBar = null;
			_menu = null;
			_taskbarOpener = null;
		};
		return w;
	}

	private TrayCardView CreateView(TrayCardKind kind, SKRectI slot, ThemePalette theme, float animationSpeed)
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
		var view = new TrayCardView(theme, kind, _icons, CloseMenuBarCard);
		var stopScrolling = AttachScrolling(view, kind switch { TrayCardKind.Calendar => 48, TrayCardKind.Notifications => 64, _ => 38 }, reduceMotion);
		var timer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(kind switch { TrayCardKind.Calendar => 30, TrayCardKind.Notifications => 1, TrayCardKind.Sound => .2, _ => .25 })
		};
		view.Released += timer.Stop;
		try
		{
			switch (kind)
			{
				case TrayCardKind.Calendar:
					void OpenNotifications()
					{
						if (NotificationsEnabled && _menu is { Anchor: { } clock } menu && menu.View == view)
							ShowPage(menu, clock, TrayCardKind.Notifications, theme, animationSpeed);
					}
					view.BuildCalendar(DateTime.Today, day => Task.Run(() => ReadAgenda(day)), timer, stopScrolling,
						NotificationsEnabled ? OpenNotifications : null);
					break;
				case TrayCardKind.Input: view.BuildInput(overlays); break;
				case TrayCardKind.Sound: view.BuildSound(audioService, timer, reduceMotion); break;
				case TrayCardKind.Battery: view.BuildBattery(power); break;
				case TrayCardKind.Bluetooth: view.BuildBluetooth(devices); break;
				case TrayCardKind.Network: view.BuildNetwork(timer, devices, overlays.NetworkStatusMonitor?.Snapshot.Kind == NetworkKind.Ethernet); break;
				case TrayCardKind.ControlCenter: view.BuildControlCenter(timer, slot, devices, brightness, audioService, reduceMotion, notices); break;
				case TrayCardKind.Notifications: view.BuildNotifications(notices, openNotificationSettings, timer); break;
			}
			if (kind is TrayCardKind.Calendar or TrayCardKind.Sound or TrayCardKind.Network or TrayCardKind.ControlCenter or TrayCardKind.Notifications) timer.Start();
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
