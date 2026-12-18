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
	private void BuildSound(W w, StackPanel body, StackPanel list, ScrollViewer scroll, DispatcherTimer timer)
	{
		bool busy=false;
		var heading = new DockPanel();
		var pct = Label("", 16, true);
		DockPanel.SetDock(pct, Dock.Right);
		heading.Children.Add(pct);
		heading.Children.Add(Label(L("扬声器", "Sound"), 18, true));
		body.Children.Add(heading);
		var controls = new DockPanel
		{
			Margin = new Thickness(0, 8, 0, 12)
		};
		var mute = Tap(L("静音", "Mute"), () => audioService.QueueMuteToggle());
		DockPanel.SetDock(mute, Dock.Left);
		controls.Children.Add(mute);
		mute.ToolTip = L("切换静音", "Toggle mute");
		var level = new Slider
		{
			Template = SoundTemplate.Value,
			Maximum = 100,
			Minimum = 0,
			IsMoveToPointEnabled = true,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(8, 0, 0, 0)
		};
		controls.Children.Add(level);
		body.Children.Add(controls);
		body.Children.Add(Label(L("声音输出", "Output devices"), 12));
		body.Children.Add(scroll);
		bool syncing = false;
		int tick = 0;
		string last = "";
		level.ValueChanged += (_, _) =>
		{
			if (!syncing)
				audioService.QueueVolumeChange((float)level.Value / 100, true);
		};
		void UpdateSound()
		{
			var vol = audioService.VolumeSnapshot;
			syncing = true;
			if (!level.IsMouseCaptureWithin)
				level.Value = vol.Level * 100;
			syncing = false;
			pct.Text = Math.Round(level.Value) + "%";
			var speaker = (TextBlock)mute.Child;
			speaker.FontFamily = new FontFamily("Segoe MDL2 Assets");
			speaker.FontSize = 17;
			speaker.Text = vol.Muted ? "\uE74F" : "\uE767";
			speaker.Foreground = vol.Muted ? Ink("FF9B9B") : Ink("A9D6FF");
			if (tick++ % 10 != 0 || busy)
				return;
			busy = true;
			_ = Task.Run(() =>
			{
				try
				{
					var outputs = AudioOutputCatalog.ListOutputs();
					var key = string.Join("|", outputs.Select(d => d.Id + d.Name + d.IsDefault));
					_ = w.Dispatcher.BeginInvoke(new Action(() =>
					{
						if (w != _trayCard || key == last)
							return;
						last = key;
						list.Children.Clear();
						foreach (var d in outputs)
							Row(list, true, (d.IsDefault ? "✓   " : "") + d.Name, d.IsDefault ? L("当前输出", "Selected") : "", () =>
							{
								if (d.IsDefault)
									return;
								if (AudioOutputCatalog.SetDefaultOutput(d.Id))
								{
									audioService.QueueDefaultDeviceRefresh();
									tick = 0;
								}
								else
									pct.Text = L("切换失败", "Failed");
							});
					}));
				}
				finally
				{
					w.Dispatcher.BeginInvoke(new Action(() => busy = false));
				}
			});
		}

		UpdateSound();
		timer.Tick += (_, _) => UpdateSound();
	}
}
