using Brush = System.Windows.Media.Brush;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using System;
using W = System.Windows.Window;
using Windows.ApplicationModel.Appointments;
using Windows.UI.Notifications.Management;

namespace Glimbar.App.Features.Taskbar;

internal enum TrayCardKind
{
	Notifications,
	Calendar,
	Sound,
	ControlCenter
}

internal sealed partial class TrayCardCoordinator(TaskbarOverlayCoordinator overlays, AudioCoordinator audioService, DeviceConnectivityCoordinator devices, DisplayBrightnessController brightness, CalendarSubscriptionService calendar, NotificationCoordinator notices, Action<Action> post, Func<bool> reduceMotion, Func<bool> notificationsEnabled)
{
	internal int ToastCount => _toastCount;
	internal bool FreshToast => _freshToast;

	private int _toastCount;
	private bool _freshToast;
	private double _nextBellCheck;
	private bool _checkingBell;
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
		if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
			return;
		if (!notificationsEnabled())
		{
			if (_trayCard != null && _cardKind == TrayCardKind.Notifications)
				Close();
			if (_toastCount != 0)
				SetBell(0, 0);
			_bellInitialized = false;
			return;
		}

		if (_checkingBell || now < _nextBellCheck || (_trayCard != null && _cardKind == TrayCardKind.Notifications))
			return;
		_nextBellCheck = now + 2;
		_checkingBell = true;
		_ = Task.Run(async () =>
		{
			int count = -1;
			long newest = 0;
			try
			{
				var source = UserNotificationListener.Current;
				if (source.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed)
				{
					var all = await source.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
					count = all.Count;
					foreach (var t in all)
						newest = Math.Max(newest, t.CreationTime.UtcTicks);
				}
				else
					count = 0;
			}
			catch (Exception)
			{
			}

			post(() =>
			{
				_checkingBell = false;
				if (count >= 0 && notificationsEnabled() && (_trayCard == null || _cardKind != TrayCardKind.Notifications))
					SetBell(count, newest);
			});
		});
	}

	internal bool NotificationsEnabled => notificationsEnabled();

	internal bool IsOpenOn(TaskbarOverlayController bar) => _trayCard != null && _cardBar == bar;
	internal void Close() => _trayCard?.Close();
	private W? _trayCard;
	private TrayCardKind _cardKind;
	private TaskbarOverlayController? _cardBar;
	// Load the offline table only when the user opens the calendar.
	private static readonly Lazy<ILookup<string, string[]>> Days = new(() =>
	{
		using var reader = new StreamReader(new GZipStream(typeof(TrayCardCoordinator).Assembly.GetManifestResourceStream("days.tsv.gz")!, CompressionMode.Decompress));
		return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('\t')).ToLookup(x => x[0]);
	});
	internal void ShowTrayCard(SKRectI slot, TrayCardKind kind)
	{
		bool dates = kind == TrayCardKind.Calendar;
		bool audio = kind == TrayCardKind.Sound;
		bool control = kind == TrayCardKind.ControlCenter;
		var bar = overlays.ActiveOverlay;
		if (kind == TrayCardKind.Notifications && _freshToast)
		{
			_freshToast = false;
			foreach (var b in overlays.GetTaskbarOverlays())
				b.NeedsRedraw = true;
		}

		if (_trayCard is { } previous)
		{
			previous.Close();
			if (_cardKind == kind && bar == _cardBar)
				return;
		}

		_cardKind = kind;
		_cardBar = bar;
		var body = new StackPanel();
		TextOptions.SetTextFormattingMode(body, TextFormattingMode.Display);
		var w = new W
		{
			Title = control ? L("控制中心", "Control Center") : audio ? L("扬声器", "Sound") : dates ? L("世界节假日", "Calendar") : L("通知中心", "Notifications"),
			ShowInTaskbar = false,
			WindowStyle = WindowStyle.None,
			AllowsTransparency = true,
			Background = Brushes.Transparent,
			Topmost = true,
			ResizeMode = ResizeMode.NoResize,
			Width = 352,
			SizeToContent = SizeToContent.Height,
			FontFamily = new FontFamily("Microsoft YaHei UI"),
			SnapsToDevicePixels = true,
			UseLayoutRounding = true,
			Content = new Border
			{
				Background = Ink("FD191D26"),
				BorderBrush = Ink("424650"),
				BorderThickness = new Thickness(1),
				Padding = new Thickness(16),
				CornerRadius = new CornerRadius(21),
				Child = body
			}
		};
		_trayCard = w;
		w.PreviewKeyDown += (_, e) =>
		{
			if (e.Key == Key.Escape)
				w.Close();
		};
		var list = new StackPanel();
		var scroll = new ScrollViewer
		{
			Template = ScrollTemplate.Value,
			Content = list,
			Height = dates ? 158 : audio ? 166 : 294,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		if (audio)
		{
			scroll.Height = double.NaN;
			scroll.MaxHeight = 166;
			scroll.MinHeight = 42;
		}

		var glide = AttachScrolling(w, scroll, dates ? 48 : audio ? 42 : 64);
		var timer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(control ? 0.25 : audio ? 0.2 : dates ? 30 : 2)
		};

		if (dates) BuildCalendar(w, body, list, scroll, timer, glide);
		else if (control) BuildControlCenter(w, body, list, scroll, timer, bar, slot);
		else if (audio) BuildSound(w, body, list, scroll, timer);
		else BuildNotifications(w, body, list, scroll, timer);
		timer.Start();
		w.Closed += (_, _) =>
		{
			timer.Stop();
			_trayCard = null;
		};
		AttachPlacement(w, body, bar, slot, control ? 565 : dates ? 575 : audio ? 330 : 380);
		w.Show();
		w.Activate();
	}
}
