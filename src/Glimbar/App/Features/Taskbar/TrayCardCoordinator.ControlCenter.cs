using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	internal readonly record struct CenterState(bool? Wifi, bool? Bluetooth, bool? Night, bool? Focus, BrightnessSnapshot Brightness, VolumeSnapshot Volume);
	internal sealed record CenterActions(Action<string> Settings, Action Wifi, Action Bluetooth, Action Night, Action Focus,
		Action Mute, Action<int> SetBrightness, Action<int> SetVolume, Action<WifiNetwork> Network, Action Scan);

	internal void BuildControlCenter(DispatcherTimer timer, SKRectI slot, DeviceConnectivityCoordinator devices,
		DisplayBrightnessController brightness, AudioCoordinator audioService, Func<bool> reduceMotion, NotificationCoordinator notices)
	{
		bool? night = null, focus = null;
		void Night()
		{
			if (NightLightService.Toggle() is bool n) night = n;
			else Settings("ms-settings:nightlight");
		}
		void FocusMode()
		{
			if (focus is bool current && notices.TrySetDoNotDisturb(!current)) focus = !current;
			else Settings(QuietSettings);
		}
		brightness.SetTargetMonitor(System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(slot.MidX, slot.MidY)).DeviceName);
		var ui = ControlCenterControls(new CenterActions(Settings, devices.ToggleWifiPower, devices.ToggleBluetoothPower, Night, FocusMode,
			audioService.QueueMuteToggle, brightness.QueueBrightnessChange, value => audioService.QueueVolumeChange(value / 100f, true),
			devices.ChangeWifiConnection, () => devices.RefreshTrayWifi(force: true)),
			new CenterSystemActions(ControlCenterActions.ReadAsync, ControlCenterActions.ToggleAsync,
				action => Task.Run(() => ControlCenterActions.Open(action))));
		var refreshWifi = WatchNetworks(devices, ui.Networks, ui.Status);
		int cycle = 0;
		void UpdateControls()
		{
			if (cycle % 5 == 0)
				brightness.RefreshBrightnessIfDue();
			bool refresh = cycle > 0 && cycle % 20 == 0;
			if (cycle % 4 == 0) focus = notices.ManagesDoNotDisturb ? null : notices.WindowsDoNotDisturb;
			night = NightLightService.ReadCardState(night, refresh || cycle == 0);
			ui.Update(new CenterState(devices.WifiAvailable ? devices.WifiOn : null,
				devices.BluetoothAvailable ? devices.BluetoothOn : null, night, focus, brightness.Snapshot, audioService.VolumeSnapshot),
				!reduceMotion() && SystemParameters.ClientAreaAnimation);
			refreshWifi();
			cycle++;
		}

		UpdateControls();
		timer.Tick += (_, _) => UpdateControls();
	}

	private Action WatchNetworks(DeviceConnectivityCoordinator devices, Action<WifiReading?> networks, TextBlock status)
	{
		Action? stopWifi = null;
		Released += () => stopWifi?.Invoke();
		bool? running = null;
		return () =>
		{
			bool scan = !devices.WifiAvailable || devices.WifiOn;
			if (running != scan)
			{
				running = scan;
				networks(null);
				List.Children.Clear();
				if (scan)
				{
					List.Children.Add(Label(L("正在查找网络…", "Finding networks…")));
					stopWifi = devices.WatchTrayWifi(networks, () => status.Text = L("连接失败，请重试", "Connection failed"));
				}
				else
				{
					stopWifi?.Invoke();
					stopWifi = null;
					List.Children.Add(Label(L("Wi-Fi 已关闭", "Wi-Fi is off")));
				}
			}
			else if (scan) devices.RefreshTrayWifi();
		};
	}

	internal void BuildNetwork(DispatcherTimer timer, DeviceConnectivityCoordinator devices, bool ethernet)
	{
		var ui = NetworkControls(ethernet, devices.ToggleWifiPower, Settings, devices.ChangeWifiConnection, () => devices.RefreshTrayWifi(force: true));
		var refresh = WatchNetworks(devices, ui.Networks, ui.Status);
		void Update()
		{
			ui.Toggle.Visibility = devices.WifiAvailable ? Visibility.Visible : Visibility.Collapsed;
			ui.Toggle.SetChecked(devices.WifiOn, false);
			refresh();
		}
		Update();
		timer.Tick += (_, _) => Update();
	}

	internal (ToggleSwitch Toggle, Action<WifiReading?> Networks, TextBlock Status) NetworkControls(bool ethernet,
		Action toggle, Action<string> settings, Action<WifiNetwork> network, Action scan)
	{
		var button = RadioHeading(GlimbarIcon.Wifi, "Wi-Fi", toggle);
		if (ethernet) Footer(GlimbarIcon.EthernetPort, L("以太网已连接", "Ethernet connected"), () => settings("ms-settings:network-ethernet"));
		Body.Children.Add(Separator());
		var status = Label(L("可用网络", "Available networks"), 12);
		status.Margin = new Thickness(9, 3, 0, 5);
		Body.Children.Add(status);
		Body.Children.Add(Scroll);
		Body.Children.Add(Separator());
		Footer(GlimbarIcon.Settings, L("网络设置", "Network settings"), () => settings("ms-settings:network"));
		string title = status.Text;
		var updateList = WifiList(settings, network, scan);
		return (button, reading =>
		{
			if (!Active) return;
			if (reading != null && status.Text != title) status.Text = title;
			updateList(reading);
		}, status);
	}

	internal (Action<CenterState, bool> Update, Action<WifiReading?> Networks, TextBlock Status, Action More, Action Wifi)
		ControlCenterControls(CenterActions? actions, CenterSystemActions? system = null)
	{
		var header = new DockPanel();
		var gear = Tap(L("设置", "Settings"), () => actions?.Settings("ms-settings:"));
		gear.ToolTip = L("设置", "Settings");
		gear.Child = Icon(GlimbarIcon.Settings, 17, Theme.SecondaryTextBrush);
		DockPanel.SetDock(gear, Dock.Right);
		header.Children.Add(gear);
		header.Children.Add(Label(L("控制中心", "Control Center"), 16, true));
		Body.Children.Add(header);
		var tiles = new UniformGrid
		{
			Columns = 2,
			Margin = new Thickness(-3, 8, -3, 8)
		};
		Body.Children.Add(tiles);
		Action<bool?> Tile(GlimbarIcon icon, string title, Action? toggle, string uri)
		{
			var box = new DockPanel();
			var disc = new Border
			{
				Width = 32,
				Height = 32,
				CornerRadius = new CornerRadius(16),
				Child = Icon(icon, 17),
				Margin = new Thickness(0, 0, 5, 0)
			};
			box.Children.Add(disc);
			var chevron = Tap(title, () => actions?.Settings(uri));
			chevron.Child = Icon(GlimbarIcon.ChevronRight, 12, Theme.MutedTextBrush);
			chevron.MinWidth = 16;
			chevron.ToolTip = title + L("设置", " settings");
			DockPanel.SetDock(chevron, Dock.Right);
			box.Children.Add(chevron);
			var labels = new StackPanel();
			var desc = Label("", 11);
			var caption = Label(title, 12, true);
			caption.Margin = desc.Margin = new Thickness(0, 2, 0, 2);
			labels.Children.Add(caption);
			labels.Children.Add(desc);
			box.Children.Add(labels);
			var tile = new Border
			{
				Child = box,
				CornerRadius = new CornerRadius(15),
				Background = Theme.RowSubtleBackgroundBrush,
				Margin = new Thickness(3),
				Padding = new Thickness(8, 6, 4, 6)
			};
			tiles.Children.Add(tile);
			bool? current = null;
			bool initialized = false;
			BindAction(tile, title, () =>
			{
				if (current.HasValue) toggle?.Invoke();
				else actions?.Settings(uri);
			});
			return value =>
			{
				if (initialized && current == value) return;
				initialized = true;
				current = value;
				disc.Background = value == true ? Theme.HighlightBrush : Theme.RowHoverBackgroundBrush;
				((System.Windows.Shapes.Shape)disc.Child).Fill = value == true ? _onAccent : Theme.PrimaryTextBrush;
				desc.Text = value switch { true => L("已开启", "On"), false => L("已关闭", "Off"), null => L("前往设置", "Settings") };
			};
		}

		var wifi = Tile(GlimbarIcon.Wifi, "Wi-Fi", actions?.Wifi, "ms-settings:network-wifi");
		var bluetooth = Tile(GlimbarIcon.Bluetooth, L("蓝牙", "Bluetooth"), actions?.Bluetooth, "ms-settings:bluetooth");
		var night = Tile(GlimbarIcon.Moon, L("夜间模式", "Night light"), actions?.Night, "ms-settings:nightlight");
		var focus = Tile(GlimbarIcon.BellOff, QuietTitle, actions?.Focus, QuietSettings);
		Action<int, bool> Meter(string label, FrameworkElement icon, string actionName, Action click, Action<int>? change)
		{
			var line = new DockPanel();
			var button = Tap(actionName, click);
			button.Child = icon;
			button.ToolTip = actionName;
			line.Children.Add(button);
			var amount = Label("", 12, true);
			amount.Width = 42;
			amount.TextAlignment = TextAlignment.Right;
			DockPanel.SetDock(amount, Dock.Right);
			line.Children.Add(amount);
			var slider = MeterSlider(label);
			slider.Margin = new Thickness(2, 0, 2, 0);
			line.Children.Add(slider);
			slider.ValueChanged += value =>
			{
				amount.Text = value + "%";
				change?.Invoke(value);
			};
			Body.Children.Add(new Border { Child = line, Background = Theme.RowSubtleBackgroundBrush, Padding = new Thickness(5, 5, 8, 5), Margin = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(14) });
			bool? lastEnabled = null;
			return (value, enabled) =>
			{
				if (slider.IsMouseCaptureWithin) return;
				int previous = slider.Value;
				if (previous != value) slider.SetSnapshotValue(value);
				if (lastEnabled != enabled)
				{
					lastEnabled = enabled;
					slider.IsEnabled = enabled;
					slider.Opacity = enabled ? 1 : .4;
					amount.Text = enabled ? slider.Value + "%" : "—";
				}
				else if (enabled && previous != slider.Value) amount.Text = slider.Value + "%";
			};
		}
		var speaker = new TraySpeakerGlyph(_controls, 17, Theme.PrimaryTextBrush, Theme.SecondaryTextBrush);
		var brightness = Meter(L("亮度", "Brightness"), Icon(GlimbarIcon.Sun, 17), L("显示设置", "Display settings"), () => actions?.Settings("ms-settings:display"), actions?.SetBrightness);
		var volume = Meter(L("音量", "Volume"), speaker, L("切换静音", "Toggle mute"), () => actions?.Mute(), actions?.SetVolume);
		var status = Label("", 12);
		status.TextWrapping = TextWrapping.NoWrap;
		status.TextTrimming = TextTrimming.CharacterEllipsis;
		status.TextAlignment = TextAlignment.Right;
		bool wifiOff = false;
		WifiReading? deferredNetworks = null;
		void Update(CenterState state, bool animate)
		{
			if (wifiOff != (state.Wifi == false))
			{
				wifiOff = state.Wifi == false;
				Networks(null);
				status.Text = wifiOff ? L("已关闭", "Off") : "";
			}
			wifi(state.Wifi);
			bluetooth(state.Bluetooth);
			night(state.Night);
			focus(state.Focus);
			brightness(state.Brightness.Percent, state.Brightness.Available);
			volume((int)Math.Round(state.Volume.Level * 100), true);
			speaker.SetMuted(state.Volume.Muted, animate);
		}

		Body.Children.Add(Separator());
		Action? collapse = null;
		Action Disclosure(GlimbarIcon icon, string text, FrameworkElement content, TextBlock? detail = null, Action? opened = null)
		{
			var arrow = Icon(GlimbarIcon.ChevronDown, 14, Theme.MutedTextBrush);
			var rotation = new RotateTransform();
			arrow.RenderTransformOrigin = new Point(.5, .5);
			arrow.RenderTransform = rotation;
			var (button, _) = FooterRow(icon, text, arrow, detail);
			BindAction(button, text, Toggle);
			Body.Children.Add(content);
			void Show(bool open)
			{
				content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
				rotation.Angle = open ? 180 : 0;
				AutomationProperties.SetHelpText(button, open ? L("收起", "Collapse") : L("展开", "Expand"));
			}
			void Toggle()
			{
				bool open = content.Visibility != Visibility.Visible;
				collapse?.Invoke();
				collapse = null;
				if (!open) return;
				Show(true);
				collapse = () => Show(false);
				opened?.Invoke();
			}
			Show(false);
			return Toggle;
		}

		// Keep the connected name live without building a row for every nearby AP on the opening spring.
		var updateList = WifiList(actions?.Settings, actions?.Network, actions?.Scan);
		void Networks(WifiReading? reading)
		{
			if (!Active) return;
			if (reading == null)
			{
				deferredNetworks = null;
				updateList(null);
				return;
			}
			if (wifiOff) return;
			if (Scroll.Visibility == Visibility.Visible)
			{
				deferredNetworks = null;
				updateList(reading);
			}
			else deferredNetworks = reading;
			string connected = "";
			for (int i = 0; i < reading.Networks.Count; i++)
			{
				var candidate = reading.Networks[i];
				if (!candidate.Connected) continue;
				connected = candidate.Name;
				break;
			}
			if (status.Text != connected) status.Text = connected;
		}
		var wifiList = Disclosure(GlimbarIcon.Wifi, L("Wi-Fi 网络", "Wi-Fi networks"), Scroll, status, () =>
		{
			if (deferredNetworks != null) Networks(deferredNetworks);
		});
		var extra = new UniformGrid { Columns = 3 };
		Action? refresh = null;
		var more = Disclosure(GlimbarIcon.LayoutGrid, L("更多控制", "More controls"), extra, opened: () =>
		{
			refresh ??= BuildExtraControls(extra, system);
			refresh();
		});
		return (Update, Networks, status, more, wifiList);
	}

	private Action<WifiReading?> WifiList(Action<string>? settings, Action<WifiNetwork>? network, Action? scan)
	{
		WifiReading? shown = null;
		Action? resetFeedback = null;
		return reading =>
		{
			if (reading == null)
			{
				shown = null;
				resetFeedback = null;
				return;
			}
			if (shown?.Access == reading.Access && shown.Networks.SequenceEqual(reading.Networks))
			{
				resetFeedback?.Invoke();
				resetFeedback = null;
				return;
			}
			shown = reading;
			resetFeedback = null;
			List.Children.Clear();
			foreach (var n in reading.Networks.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Signal))
			{
				var name = n.Name;
				var row = new DockPanel();
				var glyph = Icon(n.Signal < 34 ? GlimbarIcon.WifiLow : n.Signal < 67 ? GlimbarIcon.WifiHigh : GlimbarIcon.Wifi, 16, n.Connected ? Accent : Theme.PrimaryTextBrush);
				glyph.Margin = new Thickness(0, 0, 6, 0);
				glyph.ToolTip = L("信号强度 ", "Signal ") + n.Signal + "%";
				row.Children.Add(glyph);
				string description = n.Connected ? L("已连接  ", "Connected  ") + n.Signal + "%" : n.Saved ? L("已保存", "Saved") : n.Secured ? L("加密", "Secured") : L("开放", "Open");
				var info = Label(description, 11);
				DockPanel.SetDock(info, Dock.Right);
				row.Children.Add(info);
				var label = Label(name, 13, true);
				label.TextWrapping = TextWrapping.NoWrap;
				label.TextTrimming = TextTrimming.CharacterEllipsis;
				row.Children.Add(label);
				var card = new Border
				{
					Child = row,
					CornerRadius = new CornerRadius(12),
					Margin = new Thickness(0, 2, 2, 2),
					Padding = new Thickness(8),
					ToolTip = n.Connected ? L("断开连接", "Disconnect") : n.JoinsAtOnce ? L("连接", "Connect") : L("在 Windows 中输入密码", "Enter password in Windows")
				};
				card.Background = n.Connected ? Theme.RowSelectedBackgroundBrush : Brushes.Transparent;
				BindAction(card, name, () =>
				{
					if (!n.Connected && !n.JoinsAtOnce)
					{
						settings?.Invoke("ms-availablenetworks:");
						return;
					}
					network?.Invoke(n);
					if (info.Text == description) resetFeedback += () => info.Text = description;
					info.Text = n.Connected ? L("正在断开", "Disconnecting") : L("正在连接", "Connecting");
				});
				List.Children.Add(card);
			}

			if (List.Children.Count == 0)
				List.Children.Add(Tap(reading.Access == Glimbar.Services.WifiAccess.Ready ? L("未发现网络 · 刷新", "No networks · Refresh") : L("打开网络设置", "Network settings"), () =>
				{
					if (reading.Access == Glimbar.Services.WifiAccess.Ready)
						scan?.Invoke();
					else
						settings?.Invoke("ms-settings:network");
				}));
		};
	}
}
