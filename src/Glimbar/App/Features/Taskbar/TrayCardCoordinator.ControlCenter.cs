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

internal sealed partial class TrayCardCoordinator
{
	private void BuildControlCenter(W w, StackPanel body, StackPanel list, ScrollViewer scroll, DispatcherTimer timer, TaskbarOverlayController? bar, SKRectI slot)
	{
		var service = new Glimbar.Rendering.WifiService();
		void Settings(string uri)
		{
			w.Close();
			NotificationCoordinator.OpenPath(uri);
		}

		var header = new DockPanel();
		var gear = Tap(L("设置  ›", "Settings  ›"), () => Settings("ms-settings:"));
		DockPanel.SetDock(gear, Dock.Right);
		header.Children.Add(gear);
		header.Children.Add(Label(L("控制中心", "Control Center"), 18, true));
		body.Children.Add(header);
		var tiles = new UniformGrid
		{
			Columns = 2,
			Margin = new Thickness(-3, 8, -3, 8)
		};
		body.Children.Add(tiles);
		var refreshers = new System.Collections.Generic.List<Action>();
		TextBlock Glyph(string text)
		{
			var g = Label(text, 16, true);
			g.FontFamily = new FontFamily("Segoe MDL2 Assets");
			g.HorizontalAlignment = HorizontalAlignment.Center;
			return g;
		}

		void Tile(string icon, string title, Func<bool> enabled, Func<bool> on, Action toggle, string uri)
		{
			var box = new DockPanel();
			var disc = new Border
			{
				Width = 32,
				Height = 32,
				CornerRadius = new CornerRadius(16),
				Child = Glyph(icon),
				Margin = new Thickness(0, 0, 5, 0)
			};
			box.Children.Add(disc);
			var chevron = Tap("›", () => Settings(uri));
			chevron.MinWidth = 16;
			chevron.ToolTip = title + L("设置", " settings");
			DockPanel.SetDock(chevron, Dock.Right);
			box.Children.Add(chevron);
			var labels = new StackPanel();
			var desc = Label("", 11);
			labels.Children.Add(Label(title, 12, true));
			labels.Children.Add(desc);
			box.Children.Add(labels);
			var tile = new Border
			{
				Child = box,
				CornerRadius = new CornerRadius(15),
				Background = Ink("2A303D"),
				Margin = new Thickness(3),
				Padding = new Thickness(8, 6, 4, 6),
				Cursor = Cursors.Hand
			};
			tile.MouseEnter += (_, _) => tile.Background = Ink("374358");
			tile.MouseLeave += (_, _) => tile.Background = Ink("2A303D");
			void Sync()
			{
				bool available = enabled();
				bool active = available && on();
				disc.Background = active ? Ink("317BEA") : Ink("454F62");
				desc.Text = available ? (active ? L("已开启", "On") : L("已关闭", "Off")) : L("前往设置", "Settings");
			}

			tile.MouseLeftButtonUp += (_, e) =>
			{
				e.Handled = true;
				if (!enabled())
				{
					Settings(uri);
					return;
				}

				toggle();
				Sync();
			};
			tiles.Children.Add(tile);
			refreshers.Add(Sync);
			Sync();
		}

		Tile("\uE701", "Wi-Fi", () => devices.WifiAvailable, () => devices.WifiOn, devices.ToggleWifiPower, "ms-settings:network-wifi");
		Tile("\uE702", L("蓝牙", "Bluetooth"), () => devices.BluetoothAvailable, () => devices.BluetoothOn, devices.ToggleBluetoothPower, "ms-settings:bluetooth");
		bool nightAvailable = NightLightService.IsAvailable(), focusAvailable = FocusAssistController.IsFocusAssistAvailable();
		bool night = nightAvailable && NightLightService.IsEnabled(), focus = focusAvailable && FocusAssistController.IsFocusAssistEnabled();
		Tile("\uE706", L("夜间模式", "Night light"), () => nightAvailable, () => night, () =>
		{
			if (NightLightService.Toggle() is bool n)
				night = n;
			else
				Settings("ms-settings:nightlight");
		}, "ms-settings:nightlight");
		Tile("\uE708", L("专注助手", "Focus"), () => focusAvailable, () => focus, () =>
		{
			if (FocusAssistController.ToggleFocusAssist() is bool f)
				focus = f;
			else
				Settings("ms-settings:quiethours");
		}, "ms-settings:quiethours");
		if (bar != null)
			brightness.SetTargetMonitor(System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(slot.MidX, slot.MidY)).DeviceName);
		void Meter(bool display)
		{
			var line = new DockPanel();
			FrameworkElement symbol;
			TraySpeakerGlyph? speaker = null;
			if (display)
			{
				symbol = Glyph("\uE706");
			}
			else
			{
				speaker = new TraySpeakerGlyph(16, white, white);
				symbol = speaker;
			}
			symbol.Width = 24;
			symbol.Cursor = Cursors.Hand;
			symbol.ToolTip = display ? L("显示设置", "Display settings") : L("静音或恢复", "Toggle mute");
			symbol.MouseLeftButtonUp += (_, _) =>
			{
				if (display)
					Settings("ms-settings:display");
				else
					audioService.QueueMuteToggle();
			};
			line.Children.Add(symbol);
			var amount = Label("", 12, true);
			amount.Width = 40;
			amount.TextAlignment = TextAlignment.Right;
			DockPanel.SetDock(amount, Dock.Right);
			line.Children.Add(amount);
			var s = new Slider
			{
				Template = SoundTemplate.Value,
				Maximum = 100,
				IsMoveToPointEnabled = true,
				Margin = new Thickness(6, 0, 2, 0)
			};
			line.Children.Add(s);
			bool updating = false;
			void Sync()
			{
				if (s.IsMouseCaptureWithin)
					return;
				updating = true;
				var light = brightness.Snapshot;
				var vol = audioService.VolumeSnapshot;
				s.IsEnabled = !display || light.Available;
				s.Value = display ? light.Percent : vol.Level * 100;
				if (!display)
					speaker!.SetMuted(vol.Muted, !reduceMotion() && SystemParameters.ClientAreaAnimation);
				amount.Text = s.IsEnabled ? Math.Round(s.Value) + "%" : "—";
				updating = false;
			}

			s.ValueChanged += (_, _) =>
			{
				if (updating)
					return;
				amount.Text = Math.Round(s.Value) + "%";
				if (display)
					brightness.QueueBrightnessChange((int)Math.Round(s.Value));
				else
					audioService.QueueVolumeChange((float)s.Value / 100, true);
			};
			body.Children.Add(new Border { Child = line, Background = Ink("292F3C"), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(14) });
			refreshers.Add(Sync);
			Sync();
		}

		Meter(true);
		Meter(false);
		var networkHeader = new DockPanel
		{
			Margin = new Thickness(0, 8, 0, 3)
		};
		var fold = Tap(L("收起", "Hide"), () =>
		{
			scroll.Visibility = scroll.IsVisible ? Visibility.Collapsed : Visibility.Visible;
		});
		scroll.IsVisibleChanged += (_, _) => ((TextBlock)fold.Child).Text = scroll.IsVisible ? L("收起", "Hide") : L("展开", "Show");
		DockPanel.SetDock(fold, Dock.Right);
		networkHeader.Children.Add(fold);
		var status = Label(L("Wi-Fi 网络", "Wi-Fi networks"), 14, true);
		networkHeader.Children.Add(status);
		body.Children.Add(networkHeader);
		scroll.Height = double.NaN;
		scroll.MaxHeight = 195;
		scroll.MinHeight = 38;
		body.Children.Add(scroll);
		void DrawNetworks(Glimbar.Rendering.WifiReading reading)
		{
			if (_trayCard != w)
				return;
			list.Children.Clear();
			status.Text = L("Wi-Fi 网络", "Wi-Fi networks");
			foreach (var n in reading.Networks.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Signal))
			{
				var name = n.Name;
				var row = new DockPanel();
				var glyph = Glyph("\uE701");
				glyph.ToolTip = L("信号强度 ", "Signal ") + n.Signal + "%";
				glyph.Foreground = n.Connected ? Ink("90C6FF") : white;
				row.Children.Add(glyph);
				var info = Label(n.Connected ? L("已连接  ", "Connected  ") + n.Signal + "%" : n.Saved ? L("已保存", "Saved") : n.Secured ? L("加密", "Secured") : L("开放", "Open"), 11);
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
					Cursor = Cursors.Hand,
					ToolTip = n.Connected ? L("断开连接", "Disconnect") : n.JoinsAtOnce ? L("连接", "Connect") : L("在 Windows 中输入密码", "Enter password in Windows")
				};
				var normal = Ink(n.Connected ? "243F61" : "292F3C");
				card.Background = normal;
				card.MouseEnter += (_, _) => card.Background = Ink("3A485E");
				card.MouseLeave += (_, _) => card.Background = normal;
				card.MouseLeftButtonUp += (_, e) =>
				{
					e.Handled = true;
					if (!n.Connected && !n.JoinsAtOnce)
					{
						Settings("ms-availablenetworks:");
						return;
					}

					if (n.Connected)
					{
						service.Disconnect();
						info.Text = L("正在断开", "Disconnecting");
					}
					else
					{
						service.Connect(n);
						info.Text = L("正在连接", "Connecting");
					}
				};
				list.Children.Add(card);
			}

			if (list.Children.Count == 0)
				list.Children.Add(Tap(reading.Access == Glimbar.Services.WifiAccess.Ready ? L("未发现网络 · 刷新", "No networks · Refresh") : L("打开网络设置", "Network settings"), () =>
				{
					if (reading.Access == Glimbar.Services.WifiAccess.Ready)
						service.RequestScan();
					else
						Settings("ms-settings:network");
				}));
		}

		service.ReadingChanged += reading => w.Dispatcher.BeginInvoke(new Action(() => DrawNetworks(reading)));
		service.ConnectionFailed += (_, _) => w.Dispatcher.BeginInvoke(new Action(() => status.Text = L("连接失败，请重试", "Connection failed")));
		bool? running = null;
		int cycle = 0;
		void UpdateControls()
		{
			if (cycle % 5 == 0)
				brightness.RefreshBrightnessIfDue();
			if (cycle > 0 && cycle % 20 == 0)
			{
				if (focusAvailable)
					focus = FocusAssistController.IsFocusAssistEnabled();
				nightAvailable = NightLightService.IsAvailable();
				night = nightAvailable && NightLightService.IsEnabled();
			}

			foreach (var update in refreshers)
				update();
			bool scan = !devices.WifiAvailable || devices.WifiOn;
			if (running != scan)
			{
				running = scan;
				list.Children.Clear();
				if (scan)
				{
					list.Children.Add(Label(L("正在查找网络…", "Finding networks…")));
					service.StartMonitoring();
				}
				else
				{
					service.StopMonitoring();
					list.Children.Add(Label(L("Wi-Fi 已关闭", "Wi-Fi is off")));
				}
			}
			else if (scan && cycle % 32 == 0)
				service.RequestScan();
			cycle++;
		}

		UpdateControls();
		timer.Tick += (_, _) => UpdateControls();
		w.Closed += (_, _) => service.Dispose();
	}
}
