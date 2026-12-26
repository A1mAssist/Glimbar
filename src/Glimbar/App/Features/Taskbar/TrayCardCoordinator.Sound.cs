using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
{
	internal static FrameworkElement CreateSoundPreview(ThemePalette theme, float volume, bool muted, IReadOnlyList<AudioOutput> outputs)
	{
		var card = new TrayCardView(theme, TrayCardKind.Sound, new WindowIconService(), () => { });
		var update = card.SoundControls(() => { }, _ => { }, () => false, () => { });
		update(new VolumeSnapshot(volume, muted), false);
		card.ShowOutputs(outputs, _ => { });
		return card;
	}
}

internal sealed partial class TrayCardView
{
	internal void BuildSound(AudioCoordinator audio, DispatcherTimer timer, Func<bool> reduceMotion)
	{
		void Settings(string uri)
		{
			Dismiss();
			NotificationCoordinator.OpenPath(uri);
		}
		bool selecting = false, mixer = false;
		IReadOnlyList<AudioOutput>? last = null;
		IReadOnlyList<AppVolume>? apps = null;
		var update = SoundControls(audio.QueueMuteToggle, value => audio.QueueVolumeChange(value / 100f, true), () =>
		{
			if (!mixer && !audio.AppVolumeEnabled)
			{
				Settings(QuickPartLayout.GetContextMenuUri(QuickPart.Volume));
				return false;
			}
			mixer = !mixer;
			Scroll.ScrollToTop();
			if (mixer) ShowApps();
			else DrawOutputs();
			return true;
		}, () => Settings(QuickPartLayout.GetSettingsUri(QuickPart.Volume)));

		void DrawOutputs()
		{
			if (last != null) ShowOutputs(last, Select);
			else
			{
				List.Children.Clear();
				List.Children.Add(Label(L("正在读取设备…", "Loading devices…")));
			}
		}

		void OutputsChanged(IReadOnlyList<AudioOutput> outputs)
		{
			if (last != null && outputs.SequenceEqual(last)) return;
			last = outputs;
			if (!mixer) DrawOutputs();
		}

		async void Select(AudioOutput output)
		{
			if (output.IsDefault || selecting) return;
			selecting = true;
			bool selected = await Task.Run(() => AudioOutputCatalog.SetDefaultOutput(output.Id)).ConfigureAwait(false);
			_ = Dispatcher.BeginInvoke(new Action(() =>
			{
				selecting = false;
				if (selected)
				{
					audio.QueueDefaultDeviceRefresh();
					audio.RequestOutputList();
				}
				else if (Active && !mixer)
				{
					DrawOutputs();
					List.Children.Add(Label(L("无法切换输出设备", "Could not change output")));
				}
			}));
		}

		void ShowApps()
		{
			apps = audio.AppVolumes;
			List.Children.Clear();
			if (apps.Count == 0) List.Children.Add(Label(L("暂无播放声音的应用", "No active applications")));
			foreach (var app in apps)
			{
				var line = new DockPanel { Height = 38 };
				var mute = Tap(app.Name, () => audio.ToggleAppMute(app.Id));
				mute.Child = Icon(app.Volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, 16);
				line.Children.Add(mute);
				var name = Label(app.Name);
				name.Width = 94;
				name.TextWrapping = TextWrapping.NoWrap;
				name.TextTrimming = TextTrimming.CharacterEllipsis;
				name.ToolTip = app.Name;
				line.Children.Add(name);
				var volume = MeterSlider(app.Name);
				volume.Value = (int)Math.Round(app.Volume.Level * 100);
				volume.ValueChanged += value => audio.SetAppVolume(app.Id, value / 100f);
				line.Children.Add(volume);
				List.Children.Add(line);
			}
		}

		void UpdateSound()
		{
			update(audio.VolumeSnapshot, !reduceMotion() && SystemParameters.ClientAreaAnimation);
			if (mixer && apps != audio.AppVolumes && !List.IsMouseCaptureWithin) ShowApps();
		}

		audio.OutputsChanged += OutputsChanged;
		Released += () => audio.OutputsChanged -= OutputsChanged;
		if (audio.Outputs.Count > 0) last = audio.Outputs;
		else audio.RequestOutputList();
		DrawOutputs();
		UpdateSound();
		timer.Tick += (_, _) => UpdateSound();
	}

	private Border Separator() => new()
	{
		Height = 1, Background = Theme.RowHoverBackgroundBrush, Margin = new Thickness(7, 6, 7, 5)
	};

	internal Action<VolumeSnapshot, bool> SoundControls(Action toggle, Action<int> setVolume, Func<bool> mixer, Action settings)
	{
		var heading = new DockPanel { Margin = new Thickness(4, 0, 7, 0) };
		var speaker = new TraySpeakerGlyph(_controls, 19, Accent, Theme.SecondaryTextBrush);
		var mute = Tap(L("切换静音", "Toggle mute"), toggle);
		mute.ToolTip = L("切换静音", "Toggle mute");
		mute.Child = speaker;
		heading.Children.Add(mute);
		var percent = Label("", 13, true);
		percent.Foreground = Accent;
		DockPanel.SetDock(percent, Dock.Right);
		heading.Children.Add(percent);
		heading.Children.Add(Label(L("声音", "Sound"), 16, true));
		Body.Children.Add(heading);
		var level = MeterSlider(L("音量", "Volume"));
		level.Margin = new Thickness(2, 0, 2, 2);
		Body.Children.Add(level);
		Body.Children.Add(Separator());
		string outputs = L("输出设备", "Output devices"), apps = L("应用音量", "App volume");
		var section = Label(outputs, 12);
		section.Margin = new Thickness(9, 3, 0, 5);
		Body.Children.Add(section);
		Body.Children.Add(Scroll);
		Body.Children.Add(Separator());
		TextBlock Footer(GlimbarIcon icon, string text, Action action)
		{
			var row = new DockPanel { Margin = new Thickness(10, 0, 10, 0) };
			row.Children.Add(Icon(icon, 15, Theme.SecondaryTextBrush));
			var arrow = Icon(GlimbarIcon.ChevronRight, 13, Theme.MutedTextBrush);
			DockPanel.SetDock(arrow, Dock.Right);
			row.Children.Add(arrow);
			var caption = Label(text);
			caption.Foreground = Theme.PrimaryTextBrush;
			caption.Margin = new Thickness(10, 0, 0, 0);
			row.Children.Add(caption);
			var button = new Border { Height = 32, Child = row, Background = Brushes.Transparent, CornerRadius = new CornerRadius(9) };
			BindAction(button, text, action);
			Body.Children.Add(button);
			return caption;
		}
		TextBlock? switcher = null;
		switcher = Footer(GlimbarIcon.Music, apps, () =>
		{
			if (mixer()) (section.Text, switcher!.Text) = (switcher!.Text, section.Text);
		});
		Footer(GlimbarIcon.Settings, L("声音设置", "Sound settings"), settings);
		bool syncing = false;
		level.ValueChanged += value =>
		{
			percent.Text = value + "%";
			if (!syncing) setVolume(value);
		};
		return (snapshot, animate) =>
		{
			syncing = true;
			if (!level.IsMouseCaptureWithin) level.Value = (int)Math.Round(snapshot.Level * 100);
			syncing = false;
			percent.Text = level.Value + "%";
			speaker.SetMuted(snapshot.Muted, animate);
		};
	}

	internal void ShowOutputs(IReadOnlyList<AudioOutput> outputs, Action<AudioOutput> select)
	{
		List.Children.Clear();
		if (outputs.Count == 0) List.Children.Add(Label(L("没有可用的输出设备", "No output devices")));
		foreach (var output in outputs)
		{
			var row = new DockPanel { Margin = new Thickness(9, 0, 10, 0) };
			string name = output.Name;
			var icon = name.Contains("耳机") || name.Contains("head", StringComparison.OrdinalIgnoreCase) || name.Contains("pods", StringComparison.OrdinalIgnoreCase)
				? GlimbarIcon.Headphones : name.Contains("显示器") || name.Contains("monitor", StringComparison.OrdinalIgnoreCase) || name.Contains("HDMI", StringComparison.OrdinalIgnoreCase)
					? GlimbarIcon.Monitor : GlimbarIcon.Volume;
			row.Children.Add(Icon(icon, 17, output.IsDefault ? Accent : Theme.SecondaryTextBrush));
			if (output.IsDefault)
			{
				var check = Icon(GlimbarIcon.Check, 16, Accent);
				DockPanel.SetDock(check, Dock.Right);
				row.Children.Add(check);
			}
			var label = Label(name, 13, output.IsDefault);
			label.Foreground = Theme.PrimaryTextBrush;
			label.Margin = new Thickness(10, 0, 4, 0);
			label.TextWrapping = TextWrapping.NoWrap;
			label.TextTrimming = TextTrimming.CharacterEllipsis;
			row.Children.Add(label);
			var item = new Border
			{
				Child = row, Height = 36, Margin = new Thickness(0, 1, 0, 1), CornerRadius = new CornerRadius(10),
				Background = output.IsDefault ? Theme.RowSelectedBackgroundBrush : Brushes.Transparent,
				ToolTip = output.Full.Length > 0 ? output.Full : name
			};
			BindAction(item, output.IsDefault ? name + L("，当前输出", ", selected") : name, () => select(output));
			List.Children.Add(item);
		}
	}
}
