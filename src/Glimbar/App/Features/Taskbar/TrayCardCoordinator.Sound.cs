using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App.Features.Connectivity;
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
		bool selecting = false;
		Action<IReadOnlyList<AppVolume>>? mixer = null;
		IReadOnlyList<AudioOutput>? last = null;
		IReadOnlyList<AppVolume>? apps = null;
		var update = SoundControls(audio.QueueMuteToggle, value => audio.QueueVolumeChange(value / 100f, true), () =>
		{
			if (mixer == null && !audio.AppVolumeEnabled)
			{
				Settings(QuickPartLayout.GetContextMenuUri(QuickPart.Volume));
				return false;
			}
			Scroll.ScrollToTop();
			if (mixer == null)
			{
				mixer = AppVolumeControls(id => audio.ToggleAppMute(id), (id, value) => audio.SetAppVolume(id, value / 100f));
				mixer(apps = audio.AppVolumes);
			}
			else
			{
				mixer = null;
				apps = null;
				DrawOutputs();
			}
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
			if (mixer == null) DrawOutputs();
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
				else if (Active && mixer == null)
				{
					DrawOutputs();
					List.Children.Add(Label(L("无法切换输出设备", "Could not change output")));
				}
			}));
		}

		void UpdateSound()
		{
			update(audio.VolumeSnapshot, !reduceMotion() && SystemParameters.ClientAreaAnimation);
			if (mixer != null && apps != audio.AppVolumes && !List.IsMouseCaptureWithin)
				mixer(apps = audio.AppVolumes);
		}

		audio.OutputsChanged += OutputsChanged;
		Released += () => audio.OutputsChanged -= OutputsChanged;
		if (audio.Outputs.Count > 0) last = audio.Outputs;
		else audio.RequestOutputList();
		DrawOutputs();
		UpdateSound();
		timer.Tick += (_, _) => UpdateSound();
	}

	internal Action<IReadOnlyList<AppVolume>> AppVolumeControls(Action<int> toggleMute, Action<int, int> setVolume)
	{
		var rows = new List<(int Id, Border Button, CompactSlider Volume, bool Muted)>();
		List.Children.Clear();
		return apps =>
		{
			if (rows.Count == 0 && apps.Count > 0) List.Children.Clear();
			// Mixer snapshots are ordered by stable lifetime ID; keep retained controls attached.
			for (int i = 0; i < apps.Count; i++)
			{
				var app = apps[i];
				while (i < rows.Count && rows[i].Id < app.Id)
				{
					rows.RemoveAt(i);
					List.Children.RemoveAt(i);
				}
				if (i == rows.Count || rows[i].Id != app.Id)
				{
					int id = app.Id;
					var mute = Tap(app.Name, () => toggleMute(id));
					mute.Child = Icon(app.Volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, 16);
					var name = Label(app.Name);
					name.Width = 94;
					name.TextWrapping = TextWrapping.NoWrap;
					name.TextTrimming = TextTrimming.CharacterEllipsis;
					name.ToolTip = app.Name;
					var volume = MeterSlider(app.Name);
					volume.ValueChanged += value => setVolume(id, value);
					List.Children.Insert(i, new DockPanel { Height = 38, Children = { mute, name, volume } });
					rows.Insert(i, (id, mute, volume, app.Volume.Muted));
				}
				var row = rows[i];
				if (row.Muted != app.Volume.Muted)
				{
					row.Button.Child = Icon(app.Volume.Muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, 16);
					row.Muted = app.Volume.Muted;
					rows[i] = row;
				}
				row.Volume.SetSnapshotValue((int)Math.Round(app.Volume.Level * 100));
			}
			if (rows.Count > apps.Count)
			{
				List.Children.RemoveRange(apps.Count, rows.Count - apps.Count);
				rows.RemoveRange(apps.Count, rows.Count - apps.Count);
			}
			if (List.Children.Count == 0) List.Children.Add(Label(L("暂无播放声音的应用", "No active applications")));
		};
	}

	internal Action<VolumeSnapshot, bool> SoundControls(Action toggle, Action<int> setVolume, Func<bool> mixer, Action settings)
	{
		var heading = new DockPanel { Margin = new Thickness(4, 0, 7, 0) };
		var speaker = new TraySpeakerGlyph(_controls, 19, _menu ? Theme.PrimaryTextBrush : Accent, Theme.SecondaryTextBrush);
		var mute = Tap(L("切换静音", "Toggle mute"), toggle);
		mute.ToolTip = L("切换静音", "Toggle mute");
		mute.Child = speaker;
		heading.Children.Add(mute);
		var percent = Label("", 13, true);
		percent.Foreground = _menu ? Theme.PrimaryTextBrush : Accent;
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
		TextBlock? switcher = null;
		switcher = Footer(GlimbarIcon.Music, apps, () =>
		{
			if (mixer()) (section.Text, switcher!.Text) = (switcher!.Text, section.Text);
		});
		Footer(GlimbarIcon.Settings, L("声音设置", "Sound settings"), settings);
		int shown = -1;
		void ShowPercent(int value)
		{
			if (shown == value) return;
			shown = value;
			percent.Text = value + "%";
		}
		level.ValueChanged += value =>
		{
			ShowPercent(value);
			setVolume(value);
		};
		return (snapshot, animate) =>
		{
			if (!level.IsMouseCaptureWithin) level.SetSnapshotValue((int)Math.Round(snapshot.Level * 100));
			ShowPercent(level.Value);
			speaker.SetMuted(snapshot.Muted, animate);
		};
	}

	internal void ShowOutputs(IReadOnlyList<AudioOutput> outputs, Action<AudioOutput> select)
	{
		List.Children.Clear();
		if (outputs.Count == 0) List.Children.Add(Label(L("没有可用的输出设备", "No output devices")));
		foreach (var output in outputs)
		{
			string name = string.IsNullOrWhiteSpace(output.Full) ? output.Name : output.Full;
			int suffix = name.IndexOf(" (", StringComparison.Ordinal);
			string? device = suffix > 0 && name.EndsWith(')') && name.Length > suffix + 3
				? name[(suffix + 2)..^1] : null;
			var icon = name.Contains("耳机") || name.Contains("head", StringComparison.OrdinalIgnoreCase) || name.Contains("pods", StringComparison.OrdinalIgnoreCase)
				? GlimbarIcon.Headphones : name.Contains("显示器") || name.Contains("monitor", StringComparison.OrdinalIgnoreCase) || name.Contains("HDMI", StringComparison.OrdinalIgnoreCase)
					? GlimbarIcon.Monitor : GlimbarIcon.Volume;
			Choice(icon, device == null ? name : name[..suffix], output.IsDefault, () => select(output), name, subtitle: device);
		}
	}
}
