using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TourStageRenderer
{
	private void EnsureGameStripWidth()
	{
		if (_gameStripWidth > 0f)
		{
			return;
		}
		var measurePanels = new CardPanelController(IslandMetrics.Default);
		IslandSurfaceHost.ApplySettingsToRenderer(_island, measurePanels, _settings);
		measurePanels.SetMediaSessionAvailable(true);
		measurePanels.SetOverlayWidth(IslandMetrics.Default.OverlayWidth);
		measurePanels.SetOverlayActive(true);
		measurePanels.SnapToTargets();
		DateTimeOffset now = DateTimeOffset.Now;
		using (SKSurface scratch = SKSurface.Create(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul)))
		{
			_island.DrawFrame(scratch.Canvas, 1f, IslandSurfaceWidth, measurePanels, CreateMedia(now), _cover, default,
				CreateContent(TourArtworkKind.GameStrip, now), now, 0.0);
		}
		_gameStripWidth = Math.Clamp(_island.OverlayWidth, 120f, IslandSurfaceWidth - 40f);
		IslandSurfaceHost.ApplySettingsToRenderer(_island, _panels, _settings);
		_island.ReduceMotion = false;
		_panels.ReduceMotion = false;
	}

	private MediaSnapshot CreateMedia(DateTimeOffset now)
	{
		IslandSurfaceHost.Song track = IslandSurfaceHost.PreviewTracks[_trackIndex];
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(_playbackSeconds), TimeSpan.FromSeconds(track.Length), now, true);
		return new MediaSnapshot(true, true, track.Title, track.Artist, "Glimbar.Preview", timeline,
			canSeek: true, canSkipNext: true, canSkipPrevious: true, artworkVersion: _trackIndex + 1, album: track.Album);
	}

	private PanelContent CreateContent(TourArtworkKind kind, DateTimeOffset now)
	{
		var content = PanelContent.Empty with
		{
			Shelf = CreateShelfItems(),
			ShelfTabAvailable = true,
			PhoneTabAvailable = true,
			Clipboard = CreateClipboardEntries(now),
			ClipboardFilter = ClipFilter.All
		};
		return kind switch
		{
			TourArtworkKind.GameStrip => content with
			{
				OverlayItems = OverlayItem.Fps | OverlayItem.Cpu | OverlayItem.Gpu | OverlayItem.Ram,
				Stats = CreateLiveStats(),
				Fps = CreateLiveFps()
			},
			_ => content
		};
	}

	private StatsSnapshot CreateLiveStats()
	{
		float t = (float)_clock.Elapsed.TotalSeconds;
		float slow = MathF.Sin(t * 1.35f);
		float medium = MathF.Sin(t * 2.15f + 0.8f);
		return new StatsSnapshot(
			21f + 2.6f * slow,
			15f + 1.9f * medium,
			47f + 0.6f * slow,
			12_000_000d * (1.0 + 0.14 * medium),
			1_500_000d * (1.0 + 0.18 * slow),
			15.2d,
			32.0d);
	}

	private float CreateLiveFps() => 144f + MathF.Round(MathF.Sin((float)_clock.Elapsed.TotalSeconds * 1.9f) * 1.7f);

	private static IReadOnlyList<ShelfItem> CreateShelfItems() =>
	[
		new ShelfItem(Path.Combine("Glimbar tour", "Launch film.mp4"), "Launch film.mp4", "mp4", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Invoice-October.pdf"), "Invoice-October.pdf", "pdf", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Brand kit.zip"), "Brand kit.zip", "zip", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Night drive.mp3"), "Night drive.mp3", "mp3", false)
	];

	private static IReadOnlyList<ClipboardEntry> CreateClipboardEntries(DateTimeOffset now) =>
	[
		new ClipboardEntry("https://github.com/A1mAssist/Glimbar", "https://github.com/A1mAssist/Glimbar", now.AddMinutes(-2), pinned: true),
		new ClipboardEntry("Design review tomorrow at 10:30", "Design review tomorrow at 10:30", now.AddMinutes(-8)),
		new ClipboardEntry("git switch -c island-tour", "git switch -c island-tour", now.AddMinutes(-14)),
		new ClipboardEntry("The build is green. Ship it after lunch.", "The build is green. Ship it after lunch.", now.AddHours(-1))
	];

	private TaskbarScene CreateTaskbarScene(TaskbarScene? live, out int ownTrayIndex)
	{
		var apps = new List<TaskbarApp>();
		var appIcons = new Dictionary<string, SKImage>(StringComparer.OrdinalIgnoreCase);
		IReadOnlyList<TaskbarApp> liveApps = live?.Apps ?? Array.Empty<TaskbarApp>();
		if (liveApps.Count > 0)
		{
			foreach (TaskbarApp app in liveApps.Where(app => app.IsActive).Concat(liveApps.Where(app => !app.IsActive)))
			{
				if (apps.Count >= MaxTaskbarApps || apps.Any(existing => existing.AppKey == app.AppKey))
				{
					continue;
				}
				apps.Add(app);
			}
			if (live?.AppIcons != null)
			{
				foreach (var pair in live.AppIcons)
				{
					appIcons[pair.Key] = pair.Value;
				}
			}
		}

		IReadOnlyList<TaskbarPin> pins = _settings.TaskbarPins ?? TaskbarPinStore.ReadPins();
		var (pinnedApps, _) = TaskbarPinStore.BuildPinnedApps(pins);
		if (apps.Count == 0)
		{
			foreach (PinnedApp pin in pinnedApps)
			{
				if (apps.Count >= MaxTaskbarApps || string.IsNullOrEmpty(pin.AppKey))
				{
					continue;
				}
				apps.Add(new TaskbarApp(pin.AppKey, pin.Name, pin.LaunchPath, Array.Empty<TaskWindow>(), true));
			}
		}
		foreach (PinnedApp pin in pinnedApps)
		{
			if (appIcons.ContainsKey(pin.AppKey))
			{
				continue;
			}
			SKImage? icon = LoadAppIcon(pin.LaunchPath);
			if (icon != null)
			{
				appIcons[pin.AppKey] = icon;
				_ownedImages.Add(icon);
			}
		}
		foreach (TaskbarApp app in apps)
		{
			if (appIcons.ContainsKey(app.AppKey))
			{
				continue;
			}
			SKImage? icon = LoadAppIcon(app.LaunchPath);
			if (icon != null)
			{
				appIcons[app.AppKey] = icon;
				_ownedImages.Add(icon);
			}
		}

		SKImage? ownIcon = LoadGlimbarIcon();
		TrayIconState ownTray = new("glimbar-tour", "Glimbar", ownIcon, true, Environment.ProcessId)
		{
			PreferenceKey = "glimbar-tour"
		};
		var tray = new List<TrayIconState>();
		int otherCount = 0;
		foreach (TrayIconState icon in live?.Tray ?? Array.Empty<TrayIconState>())
		{
			bool isOwn = IsGlimbarTrayIcon(icon);
			if (isOwn)
			{
				if (!tray.Any(IsGlimbarTrayIcon))
				{
					ownTray = new TrayIconState(icon.Id, string.IsNullOrWhiteSpace(icon.Title) ? "Glimbar" : icon.Title,
						icon.Icon ?? ownIcon, true, Environment.ProcessId)
					{
						PreferenceKey = icon.PreferenceKey
					};
					tray.Add(ownTray);
				}
			}
			else if (otherCount < MaxOtherTrayIcons && icon.Icon != null)
			{
				tray.Add(new TrayIconState(icon.Id, icon.Title, icon.Icon, true, icon.ProcessId)
				{
					PreferenceKey = icon.PreferenceKey
				});
				otherCount++;
			}
		}
		if (!tray.Any(IsGlimbarTrayIcon))
		{
			tray.Insert(Math.Min(tray.Count, 2), ownTray);
		}
		ownTrayIndex = tray.FindIndex(IsGlimbarTrayIcon);

		QuickStatus quick = live?.Quick ?? new QuickStatus(
			new NetworkSnapshot(NetworkKind.Wifi, 3), 0.68f, false, false, 0, false);
		var extras = new TaskbarExtras(true, true, _cover, live?.Extras.Timer);
		return new TaskbarScene(apps, appIcons, tray, quick, extras, DateTime.Now, _ => false,
			live?.BadgeOf, live?.LargeIcons, live?.AppBadgeOf, live?.Input, quiet: false)
		{
			ShowClockSeconds = _settings.TaskbarClockSeconds,
			ShowLaunchpad = _settings.LaunchpadEnabled && _settings.LaunchpadOnTaskbar
		};
	}

	private static SKImage? LoadAppIcon(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		string source = path;
		if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				string target = ShortcutResolver.ResolveShortcut(path).Target;
				if (!string.IsNullOrWhiteSpace(target))
				{
					source = target;
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
			{
				AppLogger.Log("Tour icon target: " + exception.Message);
			}
		}
		return ShellIconExtractor.GetShellIcon(source, 32);
	}

	private static bool IsGlimbarTrayIcon(TrayIconState icon) =>
		icon.ProcessId == Environment.ProcessId ||
		icon.Id.Contains("glimbar", StringComparison.OrdinalIgnoreCase) ||
		icon.Title.Contains("Glimbar", StringComparison.OrdinalIgnoreCase);

	private SKImage? LoadGlimbarIcon()
	{
		SKImage? image = null;
		string? processPath = Environment.ProcessPath;
		if (!string.IsNullOrEmpty(processPath))
		{
			image = ShellIconExtractor.GetShellIcon(processPath, 32);
		}
		if (image == null)
		{
			using Stream? stream = typeof(TourStageRenderer).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
			if (stream != null)
			{
				using SKData data = SKData.Create(stream);
				image = SKImage.FromEncodedData(data);
			}
		}
		if (image != null)
		{
			_ownedImages.Add(image);
		}
		return image;
	}
}
