using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Demo;

internal sealed class DemoCoordinator : IDisposable
{
	private const int WindowDelayMs = 1500;
	private const int ImageSize = 240;
	private const string Message = "Are we still on for 7? I can bring the projector.";

	internal static readonly Snippet[] Snippets = new Snippet[3]
	{
		new Snippet("Home address", "12 Long Street\nLeeds LS1 4AB"),
		new Snippet("Thanks", "Thanks so much, I'll get back to you by Friday."),
		new Snippet("Standup link", "https://meet.example.org/standup")
	};

	private readonly RuntimeSettingsStore _settingsStore;
  private readonly SettingsCoordinator _settingsCoordinator;
  private readonly SettingsWindowService _settingsWindow;
  private readonly RemindersCoordinator _reminders;
  private readonly OnboardingCoordinator _onboarding;
  private readonly WidgetWindowManager _widgetWindows;
  private readonly DesktopWidgetCoordinator _desktopWidgets;
  private readonly FocusTimerCoordinator _focus;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
  private readonly ShelfCoordinator _shelf;
  private readonly ClipboardCoordinator _clipboard;
  private readonly NotificationCoordinator _notifications;
  private readonly DeviceConnectivityCoordinator _connectivity;
  private readonly HudCoordinator _hud;
  private readonly PhoneShareCoordinator _phoneShare;
	private readonly Action<Action> _postToMainThread;
	private DisplayCoordinator _display = null!;
	private SettingsPreferencesCoordinator _settingsPreferences = null!;
	private PanelCoordinator _panelCoordinator = null!;
	private BackgroundServicesCoordinator _backgroundServices = null!;
	private Timer? _tourTimer;

	internal DemoCoordinator(
		RuntimeSettingsStore settingsStore,
    SettingsCoordinator settingsCoordinator,
    SettingsWindowService settingsWindow,
    RemindersCoordinator reminders,
    OnboardingCoordinator onboarding,
    WidgetWindowManager widgetWindows,
    DesktopWidgetCoordinator desktopWidgets,
    FocusTimerCoordinator focus,
		Stopwatch uptimeStopwatch,
		IReadOnlyList<IslandWindow> islandWindows,
    ShelfCoordinator shelf,
    ClipboardCoordinator clipboard,
    NotificationCoordinator notifications,
    DeviceConnectivityCoordinator connectivity,
    HudCoordinator hud,
    PhoneShareCoordinator phoneShare,
		Action<Action> postToMainThread)
	{
		_settingsStore = settingsStore;
    _settingsCoordinator = settingsCoordinator;
    _settingsWindow = settingsWindow;
    _reminders = reminders;
    _onboarding = onboarding;
    _widgetWindows = widgetWindows;
    _desktopWidgets = desktopWidgets;
    _focus = focus;
		_uptimeStopwatch = uptimeStopwatch;
		_islandWindows = islandWindows;
    _shelf = shelf;
    _clipboard = clipboard;
    _notifications = notifications;
    _connectivity = connectivity;
    _hud = hud;
    _phoneShare = phoneShare;
		_postToMainThread = postToMainThread;
	}

	internal void AttachCollaborators(DisplayCoordinator display, SettingsPreferencesCoordinator settingsPreferences,
		PanelCoordinator panelCoordinator, BackgroundServicesCoordinator backgroundServices)
	{
		_display = display;
		_settingsPreferences = settingsPreferences;
		_panelCoordinator = panelCoordinator;
		_backgroundServices = backgroundServices;
	}

	internal string? Mode { get; set; }

	internal void Run()
	{
		string? mode = Mode;
		switch (mode)
		{
			case null:
			case "strip":
				return;
			case "tour":
				PlayHudTour();
				return;
			case "settings":
			case string name when name.StartsWith("settings@", StringComparison.Ordinal):
				var (target, delayMs) = ParseSettings(mode, Environment.GetEnvironmentVariable("GLIMBAR_DEMO_PAGE"));
				ScheduleSettings(target, delayMs);
				return;
			case "spotlight":
				PostActionAfterDelay(6000, _onboarding.StartTour);
				return;
			case "reminder":
				_hud.RunAfterDelay(WindowDelayMs, () => _reminders.ShowNewReminderInput("Call the framer about the prints"));
				return;
			case "customagent":
				PostActionAfterDelay(800, EnableDemoAgent);
				return;
			case "desktopwidgets":
				PostActionAfterDelay(WindowDelayMs, ShowDesktopWidgets);
				return;
			case "newreminder":
				PostActionAfterDelay(WindowDelayMs, () => _reminders.ShowNewReminderInput("Call the dentist"));
				return;
			case "reminderfire":
				PostActionAfterDelay(WindowDelayMs, () =>
					_reminders.AddReminder(new Reminder("", "Stand-up with the design team", DateTimeOffset.Now.AddSeconds(3))));
				return;
		}

		if (GetCardPanel(mode) is { } panel)
			RunCard(mode, panel);
		else
			ShowHud(GetHudKind(mode));
	}

	private void PostActionAfterDelay(int delayMs, Action action) =>
		_hud.RunAfterDelay(delayMs, () => _postToMainThread(action));

	internal static ((string Page, string Section)? Target, int DelayMs) ParseSettings(string mode, string? page)
	{
		if (mode == "settings")
			return (string.IsNullOrEmpty(page) ? null : (page, page), WindowDelayMs);

		string[] parts = mode.Split('@');
		(string, string)? target = parts.Length >= 3 ? (parts[1], parts[2].Replace('_', ' ')) : null;
		int delayMs = parts.Length >= 4 && int.TryParse(parts[3], out int seconds)
			? seconds * 1000
			: WindowDelayMs;
		return (target, delayMs);
	}

	private void ScheduleSettings((string Page, string Section)? target, int delayMs)
	{
		if (target.HasValue)
			_settingsWindow.PendingSettingsTarget = target;
		_hud.RunAfterDelay(delayMs, _settingsCoordinator.OpenSettingsWindow);
	}

	private void EnableDemoAgent()
	{
		AppSettings previous = _settingsStore.Current;
		AppSettings settings = previous with { AgentsEnabled = true, CustomAgents = ["Scout"] };
		_settingsCoordinator.Store.Set(settings);
		_settingsPreferences.ApplySettings(settings, previous);
	}

	private void ShowDesktopWidgets()
	{
		_widgetWindows.UseWpfTopmostForWidgets = true;
		_settingsCoordinator.Store.Set(_settingsStore.Current with
		{
			DesktopWidgets = [new DesktopWidget("Clock", 160, 330), new DesktopWidget("Battery", 760, 330)]
		});
		_desktopWidgets.Restore();
	}

	internal static CardPanel? GetCardPanel(string mode) => mode switch
	{
		"shelf" or "phone" => CardPanel.Shelf,
		"devices" or "camera" or "call" => CardPanel.Call,
		"widgets" or "timer" => CardPanel.Widgets,
		"agents" => CardPanel.Agents,
		"launcher" => CardPanel.Launcher,
		"controls" => CardPanel.Controls,
		"proxy" => CardPanel.Proxy,
		"clipboard" => CardPanel.Clipboard,
		"notifications" => CardPanel.Notifications,
		"tiles" => CardPanel.Tiles,
		_ => null
	};

	private void RunCard(string mode, CardPanel panel)
	{
		foreach (var (delayMs, tab) in GetTabSwitches(mode, Environment.GetEnvironmentVariable))
			PostActionAfterDelay(delayMs, () => _display.ForEachCardPanel(controller => controller.SelectPanel(tab)));

		if (mode == "widgets" && Environment.GetEnvironmentVariable("GLIMBAR_DEMO_WIDGETS") is { Length: > 0 } widgets)
		{
			_settingsCoordinator.Store.Set(WithDemoWidgets(_settingsStore.Current, widgets));
			_reminders.ApplyLayout();
		}

		AddShelfItems([
			Environment.GetFolderPath(Environment.SpecialFolder.Personal),
			Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
		]);
		switch (mode)
		{
			case "shelf":
				SeedShelf();
				break;
			case "phone":
				SeedPhoneFile();
				break;
			case "clipboard":
				SeedClipboard();
				break;
			case "notifications":
				SeedNotifications();
				break;
			case "tiles":
				SeedTiles();
				break;
			case "timer":
				_focus.Toggle();
				_display.ForEachCardPanel(controller => controller.MaximizedWindowMode = MaximizedIslandMode.Visible);
				break;
		}

		_hud.RunAfterDelay(GetCardDelayMs(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_DELAY_MS")), () =>
		{
			_panelCoordinator.SelectedHudNoticeIndex = (int)panel;
			_display.InvalidateIsland();
		});
		if (mode == "phone")
			SchedulePhoneShare();
	}

	internal static int GetCardDelayMs(string? value) =>
		int.TryParse(value, out int delayMs) && delayMs > 0 ? delayMs : 2000;

	internal static IEnumerable<(int DelayMs, CardPanel Tab)> GetTabSwitches(string mode, Func<string, string?> readVariable)
	{
		if (Enum.TryParse<CardPanel>(readVariable("GLIMBAR_DEMO_TAB_TO"), ignoreCase: true, out var target))
			yield return (GetCardDelayMs(readVariable("GLIMBAR_DEMO_DELAY_MS")) + 2500, target);

		if (mode == "widgets" && readVariable("GLIMBAR_DEMO_TAB_CYCLE") == "1")
		{
			yield return (4500, CardPanel.Clipboard);
			yield return (6500, CardPanel.Widgets);
		}
	}

	private void SchedulePhoneShare()
	{
		PostActionAfterDelay(2800, () => _phoneShare.Open(_islandWindows[0], false, _uptimeStopwatch.Elapsed.TotalSeconds));
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_PHONE_ASK") == "1")
			_hud.RunAfterDelay(4300, _phoneShare.ShowCloseConfirm);
	}

	internal static AppSettings WithDemoWidgets(AppSettings settings, string widgets)
	{
		var todos = settings.Todos;
		if (todos.Count == 0)
		{
			todos = TodoListOperations.AddWithNewId(todos, "Send the invoice");
			todos = TodoListOperations.AddWithNewId(todos, "Book the dentist");
			todos = TodoListOperations.AddWithNewId(todos, "Water the plants");
			todos = TodoListOperations.ToggleDone(todos, "");
		}
		return settings with { ChosenWidgets = widgets.Split(','), Todos = todos };
	}

	private void SeedNotifications()
	{
		var message = NoticeText.FromTextElements([
			"Sam", Message,
			"Also, could you send the slides tonight? I want to check they open on the venue's laptop before we get there."
		], "Messages");
		_notifications.Enqueue(new NotificationItem(0, "Messages", "", message.Title, message.Body, null, NoticeGlyph.Message, message.Lines));
		Enqueue("Export done", "wedding_final_4k.mp4, 240.0 MB in 0:17", NoticeGlyph.Media);
		Enqueue("Script", "142 tests, 38 s, passing", NoticeGlyph.Script, "Build main");
		Enqueue("From your phone", "IMG_2041.jpg is on the shelf", NoticeGlyph.Phone);
		Enqueue("Price alert", "BTC above 70,000", NoticeGlyph.Chart);

		void Enqueue(string source, string body, NoticeGlyph glyph, string? title = null)
		{
			string app = GlimbarLocalization.Translate(source);
			_notifications.Enqueue(new NotificationItem(0, app, "", title ?? app, body, null, glyph));
		}
	}

	private void SeedTiles()
	{
		TilePayload[] tiles =
		[
			new("ci", "main", "passing", "142 tests, 38 s", null, TileState.Good, 600, false, false),
			new("deploy", "Deploy", "73%", "prod, eu-west", 0.73f, TileState.Neutral, 600, false, false),
			new("errors", "Errors 5xx", "0.4%", "last 5 min", null, TileState.Warn, 600, false, false),
			new("queue", "Render queue", "12", "oldest 4 min", null, TileState.Bad, 600, false, false)
		];
		_backgroundServices.UpsertTiles(tiles, DateTimeOffset.Now);
	}

	private void AddShelfItems(IReadOnlyList<string> paths)
	{
		_shelf.AddPathsBeingAdded(paths);
		_shelf.AddPaths(paths);
		_hud.RunAfterDelay(400, () => _shelf.RemovePathsBeingAdded(paths));
	}

	private void SeedShelf()
	{
		string folder = Path.Combine(Path.GetTempPath(), "glimbar-demo-shelf");
		Directory.CreateDirectory(folder);
		AddShelfItems([
			EnsureDemoImage(folder, "Sunset over the harbour.png"),
			EnsureDemoFile(folder, "Launch film.mp4"),
			EnsureDemoFile(folder, "Night drive.mp3"),
			EnsureDemoFile(folder, "Invoice-October.pdf"),
			EnsureDemoFile(folder, "Brand kit.zip"),
			EnsureDemoFile(folder, "IslandRenderer.cs")
		]);
	}

	private void SeedPhoneFile()
	{
		string path = Path.Combine(Path.GetTempPath(), "glimbar-demo.txt");
		File.WriteAllText(path, "Hello from the shelf.");
		_shelf.AddPaths([path]);
	}

	private void SeedClipboard()
	{
		_clipboard.SeedTexts([
			"https://example.org/notes",
			"git switch -c island-reminders",
			"#FF2D55",
			@"C:\Users\me\Documents\Quarterly report.docx",
			"The build is green: 142 tests, 38 s. Ship it after lunch, and tell the team the new island is ready to try.",
			"docs/island-notes.md"
		]);

		string image = EnsureDemoImage(Path.GetTempPath(), "glimbar-demo-clip.png");
		_clipboard.SeedImage(image, ImageSize, ImageSize);
		string folder = Path.Combine(Path.GetTempPath(), "Glimbar demo");
		Directory.CreateDirectory(folder);
		string invoice = EnsureDemoFile(folder, "Invoice October.pdf");
		string photos = EnsureDemoFile(folder, "Holiday photos.zip");
		_clipboard.SeedFiles([invoice]);
		_clipboard.SeedFiles([image, invoice, photos]);
		if (Enum.TryParse<ClipFilter>(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_CLIP_FILTER"), ignoreCase: true, out var filter))
			_clipboard.SetFilter(filter);
	}

	private static string EnsureDemoFile(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		if (!File.Exists(path))
			File.WriteAllText(path, "");
		return path;
	}

	private static string EnsureDemoImage(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		if (!File.Exists(path))
			WriteTestWallpaperImage(path);
		return path;
	}

	private static void WriteTestWallpaperImage(string path)
	{
		using var surface = SKSurface.Create(new SKImageInfo(ImageSize, ImageSize));
		var canvas = surface.Canvas;
		using var paint = new SKPaint { IsAntialias = true };
		using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 160),
			new SKColor[] { new(43, 26, 94), new(255, 94, 98), new(255, 179, 71) }, SKShaderTileMode.Clamp))
		{
			paint.Shader = sky;
			canvas.DrawRect(0, 0, ImageSize, 160, paint);
		}
		paint.Shader = null;
		paint.Color = new SKColor(255, 224, 138);
		canvas.DrawCircle(120, 150, 34, paint);
		paint.Color = new SKColor(27, 42, 74);
		canvas.DrawRect(0, 160, ImageSize, 80, paint);
		paint.Color = new SKColor(255, 179, 71, 128);
		for (int reflection = 0; reflection < 6; reflection++)
			canvas.DrawRect(90 - reflection * 6, 168 + reflection * 11, 60 + reflection * 12, 3, paint);

		using var image = surface.Snapshot();
		using var data = image.Encode(SKEncodedImageFormat.Png, 90);
		File.WriteAllBytes(path, data.ToArray());
	}

	internal static HudKind GetHudKind(string mode) => mode switch
	{
		"volume" => HudKind.Volume,
		"brightness" => HudKind.Brightness,
		"charging" => HudKind.Charging,
		"unplugged" => HudKind.Unplugged,
		"device" => HudKind.DeviceConnected,
		"notification" => HudKind.Notification,
		"welcome" => HudKind.Welcome,
		_ => HudKind.LowBattery
	};

	private void ShowHud(HudKind kind)
	{
		if (kind == HudKind.DeviceConnected)
			_connectivity.SetConnectedBluetoothDevice(new BluetoothDeviceInfo("demo", "Headphones", 82, true));
		_hud.RunAfterDelay(2000, () => ShowDemoHud(kind, 6f, NoticeGlyph.None));
	}

	private void ShowDemoHud(HudKind kind, float seconds, NoticeGlyph glyph)
	{
		if (kind == HudKind.Notification)
			_notifications.EnqueueHudNotice(new NotificationItem(0, "Messages", "", "Sam", Message, null, glyph), null, seconds);
		else
			_hud.Show(kind, seconds);
	}

	private void PlayHudTour()
	{
		_connectivity.SetConnectedBluetoothDevice(new BluetoothDeviceInfo("demo", "Headphones", 82, true));
		var tour = new DemoHudTour((kind, seconds) => _postToMainThread(() => ShowDemoHud(kind, seconds, NoticeGlyph.Message)));
		_tourTimer = new Timer(_ =>
		{
			if (tour.ShowNext() is int delayMs)
				_tourTimer?.Change(delayMs, Timeout.Infinite);
		}, null, DemoHudTour.InitialDelayMs, Timeout.Infinite);
	}

	private sealed class DemoHudTour(Action<HudKind, float> showHud)
	{
		internal const int InitialDelayMs = 8000;
		private static readonly (HudKind Kind, float Seconds)[] Steps =
		[
			(HudKind.Volume, 1.6f),
			(HudKind.Charging, 2.2f),
			(HudKind.DeviceConnected, 2.2f),
			(HudKind.Notification, 3f)
		];

		private int _nextStep;

		internal int? ShowNext()
		{
			if (_nextStep == Steps.Length)
				return null;

			var (kind, seconds) = Steps[_nextStep++];
			showHud(kind, seconds);
			return (int)(seconds * 1000f) + 900;
		}
	}

	public void Dispose()
	{
		_tourTimer?.Dispose();
		_tourTimer = null;
	}
}
