using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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

	private readonly Func<AppSettings> _settings;
	private readonly Action<AppSettings> _setSettings;
	private readonly Action<AppSettings, AppSettings?> _applySettings;
	private readonly Action _markReminderLayout;
	private readonly Action _openSettings;
	private readonly Action<(string Page, string Section)?> _setPendingSettingsTarget;
	private readonly Action _startTour;
	private readonly Action<string> _showNewReminderInput;
	private readonly Action<Reminder> _addReminder;
	private readonly Action<bool> _setWidgetsTopmost;
	private readonly Action _restoreDesktopWidgets;
	private readonly Action<Action<CardPanelController>> _forEachPanel;
	private readonly Action _toggleFocusTimer;
	private readonly Action _invalidateIsland;
	private readonly Action<int> _selectHudNotice;
	private readonly Action<double> _openPhoneShare;
	private readonly Action _showPhoneCloseConfirm;
	private readonly Func<double> _elapsedSeconds;
	private readonly Action<IReadOnlyList<string>> _suppressShelfAdds;
	private readonly Action<IReadOnlyList<string>> _releaseShelfAdds;
	private readonly Action<IReadOnlyList<string>> _addShelfPaths;
	private readonly Action<string[]> _seedClipboardTexts;
	private readonly Action<string, int, int> _seedClipboardImage;
	private readonly Action<string[]> _seedClipboardFiles;
	private readonly Action<ClipFilter> _setClipFilter;
	private readonly Action<IReadOnlyList<TilePayload>, DateTimeOffset> _upsertTiles;
	private readonly Action<NotificationItem> _enqueueNotice;
	private readonly Action<NotificationItem, Action?> _enqueueHudNotice;
	private readonly Action<BluetoothDeviceInfo> _setConnectedBluetoothDevice;
	private readonly Action<HudKind, float, string> _showHud;
	private readonly Action<int, Action> _runAfterDelay;
	private readonly Action<Action> _postToMainThread;
	private Timer? _tourTimer;

	internal DemoCoordinator(
		Func<AppSettings> settings,
		Action<AppSettings> setSettings,
		Action<AppSettings, AppSettings?> applySettings,
		Action markReminderLayout,
		Action openSettings,
		Action<(string Page, string Section)?> setPendingSettingsTarget,
		Action startTour,
		Action<string> showNewReminderInput,
		Action<Reminder> addReminder,
		Action<bool> setWidgetsTopmost,
		Action restoreDesktopWidgets,
		Action<Action<CardPanelController>> forEachPanel,
		Action toggleFocusTimer,
		Action invalidateIsland,
		Action<int> selectHudNotice,
		Action<double> openPhoneShare,
		Action showPhoneCloseConfirm,
		Func<double> elapsedSeconds,
		Action<IReadOnlyList<string>> suppressShelfAdds,
		Action<IReadOnlyList<string>> releaseShelfAdds,
		Action<IReadOnlyList<string>> addShelfPaths,
		Action<string[]> seedClipboardTexts,
		Action<string, int, int> seedClipboardImage,
		Action<string[]> seedClipboardFiles,
		Action<ClipFilter> setClipFilter,
		Action<IReadOnlyList<TilePayload>, DateTimeOffset> upsertTiles,
		Action<NotificationItem> enqueueNotice,
		Action<NotificationItem, Action?> enqueueHudNotice,
		Action<BluetoothDeviceInfo> setConnectedBluetoothDevice,
		Action<HudKind, float, string> showHud,
		Action<int, Action> runAfterDelay,
		Action<Action> postToMainThread)
	{
		_settings = settings;
		_setSettings = setSettings;
		_applySettings = applySettings;
		_markReminderLayout = markReminderLayout;
		_openSettings = openSettings;
		_setPendingSettingsTarget = setPendingSettingsTarget;
		_startTour = startTour;
		_showNewReminderInput = showNewReminderInput;
		_addReminder = addReminder;
		_setWidgetsTopmost = setWidgetsTopmost;
		_restoreDesktopWidgets = restoreDesktopWidgets;
		_forEachPanel = forEachPanel;
		_toggleFocusTimer = toggleFocusTimer;
		_invalidateIsland = invalidateIsland;
		_selectHudNotice = selectHudNotice;
		_openPhoneShare = openPhoneShare;
		_showPhoneCloseConfirm = showPhoneCloseConfirm;
		_elapsedSeconds = elapsedSeconds;
		_suppressShelfAdds = suppressShelfAdds;
		_releaseShelfAdds = releaseShelfAdds;
		_addShelfPaths = addShelfPaths;
		_seedClipboardTexts = seedClipboardTexts;
		_seedClipboardImage = seedClipboardImage;
		_seedClipboardFiles = seedClipboardFiles;
		_setClipFilter = setClipFilter;
		_upsertTiles = upsertTiles;
		_enqueueNotice = enqueueNotice;
		_enqueueHudNotice = enqueueHudNotice;
		_setConnectedBluetoothDevice = setConnectedBluetoothDevice;
		_showHud = showHud;
		_runAfterDelay = runAfterDelay;
		_postToMainThread = postToMainThread;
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
				PostActionAfterDelay(6000, _startTour);
				return;
			case "reminder":
				_runAfterDelay(WindowDelayMs, () => _showNewReminderInput("Call the framer about the prints"));
				return;
			case "customagent":
				PostActionAfterDelay(800, EnableDemoAgent);
				return;
			case "desktopwidgets":
				PostActionAfterDelay(WindowDelayMs, ShowDesktopWidgets);
				return;
			case "newreminder":
				PostActionAfterDelay(WindowDelayMs, () => _showNewReminderInput("Call the dentist"));
				return;
			case "reminderfire":
				PostActionAfterDelay(WindowDelayMs, () =>
					_addReminder(new Reminder("", "Stand-up with the design team", DateTimeOffset.Now.AddSeconds(3))));
				return;
		}

		if (GetCardPanel(mode) is { } panel)
			RunCard(mode, panel);
		else
			ShowHud(GetHudKind(mode));
	}

	private void PostActionAfterDelay(int delayMs, Action action) =>
		_runAfterDelay(delayMs, () => _postToMainThread(action));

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
			_setPendingSettingsTarget(target);
		_runAfterDelay(delayMs, _openSettings);
	}

	private void EnableDemoAgent()
	{
		AppSettings previous = _settings();
		AppSettings settings = previous with { AgentsEnabled = true, CustomAgents = ["Scout"] };
		_setSettings(settings);
		_applySettings(settings, previous);
	}

	private void ShowDesktopWidgets()
	{
		_setWidgetsTopmost(true);
		_setSettings(_settings() with
		{
			DesktopWidgets = [new DesktopWidget("Clock", 160, 330), new DesktopWidget("Battery", 760, 330)]
		});
		_restoreDesktopWidgets();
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
			PostActionAfterDelay(delayMs, () => _forEachPanel(controller => controller.SelectPanel(tab)));

		if (mode == "widgets" && Environment.GetEnvironmentVariable("GLIMBAR_DEMO_WIDGETS") is { Length: > 0 } widgets)
		{
			_setSettings(WithDemoWidgets(_settings(), widgets));
			_markReminderLayout();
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
				_toggleFocusTimer();
				_forEachPanel(controller => controller.MaximizedWindowMode = MaximizedIslandMode.Visible);
				break;
		}

		_runAfterDelay(GetCardDelayMs(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_DELAY_MS")), () =>
		{
			_selectHudNotice((int)panel);
			_invalidateIsland();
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
		PostActionAfterDelay(2800, () => _openPhoneShare(_elapsedSeconds()));
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_PHONE_ASK") == "1")
			_runAfterDelay(4300, _showPhoneCloseConfirm);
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
		_enqueueNotice(new NotificationItem(0, "Messages", "", message.Title, message.Body, null, NoticeGlyph.Message, message.Lines));
		Enqueue("Export done", "wedding_final_4k.mp4, 240.0 MB in 0:17", NoticeGlyph.Media);
		Enqueue("Script", "142 tests, 38 s, passing", NoticeGlyph.Script, "Build main");
		Enqueue("From your phone", "IMG_2041.jpg is on the shelf", NoticeGlyph.Phone);
		Enqueue("Price alert", "BTC above 70,000", NoticeGlyph.Chart);

		void Enqueue(string source, string body, NoticeGlyph glyph, string? title = null)
		{
			string app = GlimbarLocalization.Translate(source);
			_enqueueNotice(new NotificationItem(0, app, "", title ?? app, body, null, glyph));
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
		_upsertTiles(tiles, DateTimeOffset.Now);
	}

	private void AddShelfItems(IReadOnlyList<string> paths)
	{
		_suppressShelfAdds(paths);
		_addShelfPaths(paths);
		_runAfterDelay(400, () => _releaseShelfAdds(paths));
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
		_addShelfPaths([path]);
	}

	private void SeedClipboard()
	{
		_seedClipboardTexts([
			"https://example.org/notes",
			"git switch -c island-reminders",
			"#FF2D55",
			@"C:\Users\me\Documents\Quarterly report.docx",
			"The build is green: 142 tests, 38 s. Ship it after lunch, and tell the team the new island is ready to try.",
			"docs/island-notes.md"
		]);

		string image = EnsureDemoImage(Path.GetTempPath(), "glimbar-demo-clip.png");
		_seedClipboardImage(image, ImageSize, ImageSize);
		string folder = Path.Combine(Path.GetTempPath(), "Glimbar demo");
		Directory.CreateDirectory(folder);
		string invoice = EnsureDemoFile(folder, "Invoice October.pdf");
		string photos = EnsureDemoFile(folder, "Holiday photos.zip");
		_seedClipboardFiles([invoice]);
		_seedClipboardFiles([image, invoice, photos]);
		if (Enum.TryParse<ClipFilter>(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_CLIP_FILTER"), ignoreCase: true, out var filter))
			_setClipFilter(filter);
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
			_setConnectedBluetoothDevice(new BluetoothDeviceInfo("demo", "Headphones", 82, true));
		if (kind == HudKind.Notification)
			_enqueueHudNotice(new NotificationItem(0, "Messages", "", "Sam", Message, null, NoticeGlyph.None), null);

		_runAfterDelay(2000, () => _showHud(kind, 6f, ""));
	}

	private void PlayHudTour()
	{
		_setConnectedBluetoothDevice(new BluetoothDeviceInfo("demo", "Headphones", 82, true));
		_enqueueHudNotice(new NotificationItem(0, "Messages", "", "Sam", Message, null, NoticeGlyph.Message), null);

		var tour = new DemoHudTour(_showHud);
		_tourTimer = new Timer(_ =>
		{
			if (tour.ShowNext() is int delayMs)
				_tourTimer?.Change(delayMs, Timeout.Infinite);
		}, null, DemoHudTour.InitialDelayMs, Timeout.Infinite);
	}

	private sealed class DemoHudTour(Action<HudKind, float, string> showHud)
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
			showHud(kind, seconds, "");
			return (int)(seconds * 1000f) + 900;
		}
	}

	public void Dispose()
	{
		_tourTimer?.Dispose();
		_tourTimer = null;
	}
}
