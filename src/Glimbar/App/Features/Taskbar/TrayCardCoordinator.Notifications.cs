using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	private readonly NotificationList? _notificationList;
	private static readonly Dictionary<string, Task<ImageSource?>> _notificationIconCache = new(StringComparer.OrdinalIgnoreCase);
	private static readonly UiThreadService _notificationIconWorker = new();
	private readonly Dictionary<SKImage, ImageSource?> _localNotificationIconCache = new(ReferenceEqualityComparer.Instance);

	private sealed record NotificationRow(string Title, string Detail = "", SystemNotificationRecord? Toast = null,
		NoticeEntry? Local = null, bool IsStatus = false, int GroupCount = 0, bool Expanded = false)
	{
		internal long UtcTicks { get; } = Toast?.CreationTimeUtcTicks ?? Local?.At.UtcTicks ?? 0;
		internal string Key { get; } = Toast != null ? NotificationSourceKeys.GroupKey(null, Toast.AppUserModelId, null, null) : Local?.GroupKey ?? "";
	}

	private sealed class NotificationList : ItemsControl
	{
		private ObservableCollection<NotificationRow>? _rows;
		private readonly Dictionary<NotificationRow, FrameworkElement> _detached = new(ReferenceEqualityComparer.Instance);
		internal readonly HashSet<NotificationRow> FullText = new(ReferenceEqualityComparer.Instance);
		internal ScrollViewer Scroll { get; }
		internal Func<NotificationRow, FrameworkElement>? CreateRow { get; set; }

		internal NotificationList()
		{
			VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
			VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
			// Preload about half a viewport on either side, independent of each row's height.
			VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Pixel);
			VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(150));
			ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
			var scroll = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ScrollViewer");
			scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
			Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll };
			ApplyTemplate();
			Scroll = (ScrollViewer)Template.FindName("PART_ScrollViewer", this);
			Scroll.CanContentScroll = true;
			Scroll.Focusable = false;
		}

		protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
		{
			var row = (NotificationRow)item;
			((ContentPresenter)element).Content = _detached.Remove(row, out var content) && VisualTreeHelper.GetParent(content) == null
				? content : CreateRow!(row);
		}

		protected override void ClearContainerForItemOverride(DependencyObject element, object item)
		{
			// WPF recycles the presenter, not its content. Keep a small window for reversals and cache-boundary churn.
			var presenter = (ContentPresenter)element;
			if (presenter.Content is FrameworkElement content && item is NotificationRow row)
			{
				if (_detached.Count >= 16) _detached.Clear();
				_detached[row] = content;
			}
			presenter.Content = null;
		}

		internal void Update(List<NotificationRow> rows)
		{
			if (_rows == null)
			{
				ItemsSource = _rows = new ObservableCollection<NotificationRow>(rows);
				return;
			}
			var keep = rows.ToHashSet();
			for (int i = _rows.Count - 1; i >= 0; i--)
			{
				if (keep.Contains(_rows[i])) continue;
				FullText.Remove(_rows[i]);
				_rows.RemoveAt(i);
			}
			for (int i = 0; i < rows.Count; i++)
			{
				var row = rows[i];
				if (i < _rows.Count && row.Equals(_rows[i])) continue;
				int existing = i < _rows.Count ? _rows.IndexOf(row) : -1;
				if (existing > i) _rows.Move(existing, i);
				else _rows.Insert(i, row);
			}
			while (_rows.Count > rows.Count) _rows.RemoveAt(_rows.Count - 1);
			_detached.Clear();
		}
	}

	private static void RevealDismissal(FrameworkElement region, Border action)
	{
		if (InputManager.Current.MostRecentInputDevice is StylusDevice || SystemParameters.HighContrast) return;
		// Reserve the text width and tab stop without leaving an invisible destructive target.
		void Show(bool visible)
		{
			action.Opacity = visible ? 1 : 0;
			action.IsHitTestVisible = visible;
		}
		Show(false);
		region.PreviewTouchDown += (_, _) => Show(true);
		region.MouseEnter += (_, _) => Show(true);
		region.MouseLeave += (_, _) => Show(region.IsKeyboardFocusWithin);
		region.IsKeyboardFocusWithinChanged += (_, _) => Show(region.IsMouseOver || region.IsKeyboardFocusWithin);
	}

	private static Task<ImageSource?> NotificationIcon(SystemNotificationRecord toast)
	{
		var (appId, family, program) = (toast.AppUserModelId, toast.PackageFamilyName, toast.Program);
		string key = appId + "\n" + family + "\n" + program;
		lock (_notificationIconCache)
		{
			if (_notificationIconCache.TryGetValue(key, out var cached)) return cached;
			// Shell extraction needs STA but must not run on the card's dispatcher.
			return _notificationIconCache[key] = _notificationIconWorker.GetDispatcher()
				.InvokeAsync(() => LoadNotificationIcon(appId, family, program), DispatcherPriority.Background).Task;
		}
	}

	private static ImageSource? LoadNotificationIcon(string appId, string family, string program)
	{
		try
		{
			if (SystemNotificationIconResolver.LoadPng(appId, family, program) is not { } png)
				return null;
			using MemoryStream stream = new(png);
			BitmapImage bitmap = new();
			bitmap.BeginInit();
			bitmap.CacheOption = BitmapCacheOption.OnLoad;
			bitmap.StreamSource = stream;
			bitmap.EndInit();
			bitmap.Freeze();
			return bitmap;
		}
		catch (Exception) { } // Icon failure must not hide the notification.
		return null;
	}

	private Image NotificationImage(NotificationRow row)
	{
		var icon = new Image { Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Hidden };
		void Apply(ImageSource? source)
		{
			if (!Active) return;
			icon.Source = source;
			icon.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
		}
		if (row.Toast == null)
		{
			ImageSource? source = null;
			if (row.Local?.Item.Icon is { } image && !_localNotificationIconCache.TryGetValue(image, out source))
			{
				try { source = TaskViewTile.CopyIcon(image); }
				catch (Exception) { } // Icon failure must not hide the notification.
				_localNotificationIconCache[image] = source;
			}
			Apply(source);
			return icon;
		}
		var pending = NotificationIcon(row.Toast);
		if (pending.IsCompletedSuccessfully) Apply(pending.Result);
		else _ = pending.ContinueWith(task =>
		{
			Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Apply(task.IsCompletedSuccessfully ? task.Result : null));
		}, TaskScheduler.Default);
		return icon;
	}

	private static string QuietTitle => ShellPanelLauncher.IsWindows11OrLater() ? L("请勿打扰", "Do not disturb") : L("专注助手", "Focus assist");
	private static string QuietSettings => ShellPanelLauncher.IsWindows11OrLater() ? "ms-settings:notifications" : "ms-settings:quiethours";

	internal Action<bool?, bool> QuietControls(Func<bool, bool> set, Action manage, Action<string> settings)
	{
		var toggle = new ToggleSwitch(false, Theme.ToggleTheme) { LayoutTransform = new ScaleTransform(.8, .8) };
		AutomationProperties.SetName(toggle, QuietTitle);
		var options = new StackPanel { Orientation = Orientation.Horizontal };
		var rules = Tap(L("Windows 勿扰自动规则", "Windows do not disturb automatic rules"), () => settings(QuietSettings));
		rules.Child = Label(L("Windows 规则", "Windows rules"), 11);
		rules.ToolTip = L("Windows 通知设置、自动规则和优先级", "Windows notification settings, automatic rules and priority");
		rules.Margin = new Thickness(0, 1, 7, 1);
		var status = Label("", 12);
		status.MaxWidth = 90;
		bool managed = false, failed = false;
		var link = Tap("", () => { if (managed) manage(); else settings(QuietSettings); });
		link.Child = status;
		status.Foreground = Accent;
		options.Children.Add(link);
		options.Children.Add(rules);
		options.Children.Add(toggle);
		var (footer, _) = FooterRow(GlimbarIcon.BellOff, QuietTitle, options);
		footer.Height = double.NaN;
		footer.MinHeight = 32;
		void Update(bool? enabled, bool takeover)
		{
			if (toggle.IsOn != (enabled == true) || managed != takeover || !enabled.HasValue) failed = false;
			managed = takeover;
			toggle.Visibility = enabled.HasValue ? Visibility.Visible : Visibility.Collapsed;
			toggle.IsEnabled = !managed && enabled.HasValue;
			toggle.Opacity = managed ? .55 : 1;
			toggle.SetChecked(enabled == true, false);
			string message = managed ? L("Glimbar 接管", "Glimbar takeover") :
				!enabled.HasValue ? L("打开系统设置", "Open Settings") : failed ? L("切换失败，打开设置", "Failed · Settings") : "";
			status.Text = message;
			AutomationProperties.SetName(link, message);
			link.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
		}
		toggle.Toggled += enabled =>
		{
			failed = !set(enabled);
			if (failed) toggle.SetChecked(!enabled, false);
			Update(toggle.IsOn, managed);
		};
		return Update;
	}

	internal void BuildNotifications(NotificationCoordinator notices, Action openPreferences, DispatcherTimer? timer = null)
	{
		void Manage()
		{
			Dismiss();
			openPreferences();
		}
		var list = _notificationList!;
		var history = new List<NotificationRow>();
		var expanded = new HashSet<string>();
		var pendingRemovals = new HashSet<string>();
		var error = Label(L("部分通知未能清除，请重试", "Some notifications could not be cleared. Try again."), 12);
		error.Visibility = Visibility.Collapsed;
		async void Remove(IEnumerable<SystemNotificationRecord> records)
		{
			var batch = records.Where(r => pendingRemovals.Add(r.SourceKey)).ToArray();
			if (batch.Length == 0) return;
			error.Visibility = Visibility.Collapsed;
			bool success = await notices.DismissWindowsNotificationsAsync(batch).ConfigureAwait(false);
			_ = Dispatcher.BeginInvoke(new Action(() =>
			{
				foreach (var record in batch) pendingRemovals.Remove(record.SourceKey);
				if (Active && !success) error.Visibility = Visibility.Visible;
			}));
		}
		void Clear(string? group = null)
		{
			// Only act on the displayed snapshot, not new arrivals queued for the next refresh.
			var batch = history.Where(row => group == null || row.Key == group);
			foreach (var row in batch)
				if (row.Local != null) notices.RemoveNotice(row.Local);
			Remove(batch.Select(row => row.Toast).OfType<SystemNotificationRecord>());
		}
		list.CreateRow = row =>
		{
			void ToggleGroup()
			{
				if (row.Expanded) expanded.Remove(row.Key);
				else expanded.Add(row.Key);
				ShowGroups();
			}
			if (row.Expanded && row.GroupCount > 0) return NoticeGroupHeading(row, ToggleGroup, () => Clear(row.Key));
			if (row.Toast is { } toast)
				return NoticeRow(row, ToggleGroup, () =>
				{
					Dismiss();
					notices.OpenWindowsNotification(toast);
				}, () => Remove([toast]));
			if (row.Local is { } entry)
				return NoticeRow(row, ToggleGroup, () =>
				{
					Dismiss();
					NotificationCoordinator.ActivateNotice(entry);
				}, () => notices.RemoveNotice(entry));
			if (row.IsStatus)
			{
				var access = Tap(row.Title, Manage);
				access.Child = Label(row.Title + "  ›", 12);
				return access;
			}
			var empty = Label(row.Title);
			empty.TextAlignment = TextAlignment.Center;
			empty.Margin = new Thickness(0, 8, 0, 8);
			return empty;
		};
		var clear = Tap(GlimbarLocalization.Translate("Clear all"), () => Clear(), background: Theme.RowSubtleBackgroundBrush);
		var heading = Heading(GlimbarIcon.Bell, L("通知中心", "Notifications"), clear);
		string preferences = L("Glimbar 通知设置", "Glimbar notification settings");
		var gear = Tap(preferences, Manage);
		gear.Child = Icon(GlimbarIcon.Settings, 15, Theme.SecondaryTextBrush);
		gear.ToolTip = preferences;
		DockPanel.SetDock(gear, Dock.Right);
		heading.Children.Insert(heading.Children.Count - 1, gear);
		string open = L("打开 Windows 通知中心", "Open Windows notification center");
		var native = Tap(open, () => { Dismiss(); ShellPanelLauncher.OpenNotificationCenter(); });
		native.Child = Icon(GlimbarIcon.ExternalLink, 15, Theme.SecondaryTextBrush);
		native.ToolTip = open;
		DockPanel.SetDock(native, Dock.Right);
		heading.Children.Insert(heading.Children.Count - 1, native);
		var quiet = QuietControls(notices.TrySetDoNotDisturb, Manage, Settings);
		void SyncQuiet() => quiet(notices.WindowsDoNotDisturb, notices.ManagesDoNotDisturb);
		SyncQuiet();
		if (timer != null) timer.Tick += (_, _) => SyncQuiet();
		Body.Children.Add(Separator());
		Body.Children.Add(error);
		Body.Children.Add(list);

		void Notices()
		{
			history.Clear();
			bool hideBody = notices.WindowsNotificationHideBody;
			foreach (var toast in notices.WindowsNotificationRecords)
			{
				string app = toast.AppName.Length > 0 ? toast.AppName : toast.AppUserModelId;
				string content = hideBody
					? ""
					: (toast.Title.Length > 0 && !string.Equals(toast.Title, app, StringComparison.Ordinal) ? toast.Title + "\n" : "") + toast.Body;
				history.Add(new(app, content, toast));
			}
			if (history.Count == 0) error.Visibility = Visibility.Collapsed;
			foreach (var entry in notices.Queue.Snapshot)
			{
				var item = entry.Item;
				if (item.Source != NotificationSourceKind.System)
					history.Add(new(item.AppName, (item.Title == item.AppName ? "" : item.Title + "\n") + item.Body, Local: entry));
			}
			history.Sort((a, b) => b.UtcTicks.CompareTo(a.UtcTicks));
			clear.IsEnabled = history.Count > 0;
			clear.Opacity = clear.IsEnabled ? 1 : .5;
			ShowGroups();
		}

		void ShowGroups()
		{
			var keys = history.Select(row => row.Key).ToArray();
			var groups = NoticeRowBuilder.Build(keys, expanded: expanded);
			expanded.Clear();
			var rows = new List<NotificationRow>(history.Count + 1);
			foreach (var group in groups)
			{
				var row = history[group.Index];
				if (group.Header) expanded.Add(group.Key);
				if (expanded.Contains(group.Key)) rows.Add(row with { Expanded = true, GroupCount = group.More });
				else rows.Add(group.More == 0 ? row : row with { GroupCount = group.More + 1 });
			}
			switch (notices.WindowsNotificationAccessStatus)
			{
				case SystemNotificationAccessStatus.Denied:
					rows.Add(new(L("管理 Windows 通知读取权限", "Manage Windows notification access"), IsStatus: true));
					break;
				case SystemNotificationAccessStatus.Unspecified:
					rows.Add(new(L("允许 Glimbar 读取 Windows 通知", "Allow Glimbar to read Windows notifications"), IsStatus: true));
					break;
				case SystemNotificationAccessStatus.Unavailable:
					rows.Add(new(L("Windows 通知暂不可用", "Windows notifications unavailable"), IsStatus: true));
					break;
			}

			if (rows.Count == 0) rows.Add(new(L("暂无新通知", "No notifications")));
			list.Update(rows);
		}

		int pending = 0;
		void Refresh()
		{
			// The mirror and the Windows summary can change in the same batch.
			if (Interlocked.Exchange(ref pending, 1) != 0) return;
			Dispatcher.BeginInvoke(new Action(() =>
			{
				Interlocked.Exchange(ref pending, 0);
				if (Active) Notices();
			}));
		}
		Notices();
		notices.Queue.Changed += Refresh;
		notices.WindowsNotificationsChanged += Refresh;
		Released += () =>
		{
			notices.Queue.Changed -= Refresh;
			notices.WindowsNotificationsChanged -= Refresh;
		};
		notices.RequestWindowsNotificationPoll(force: true);
	}
}
