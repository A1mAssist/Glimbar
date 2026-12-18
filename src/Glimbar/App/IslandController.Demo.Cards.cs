using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	internal static CardPanel? GetDemoCardPanel(string mode) => mode switch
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

	private void RunDemoCard(string mode, CardPanel panel)
	{
		// Tab switches are timed from startup, before any sample files are created.
		foreach (var (delayMs, tab) in GetDemoTabSwitches(mode, Environment.GetEnvironmentVariable))
			PostDemoActionAfterDelay(delayMs, () => ForEachCardPanel(controller => controller.SelectPanel(tab)));

		if (mode == "widgets" && Environment.GetEnvironmentVariable("GLIMBAR_DEMO_WIDGETS") is { Length: > 0 } widgets)
		{
			_settingsStore.Set(WithDemoWidgets(_settings, widgets));
			_reminders.ApplyLayout();
		}

		AddDemoShelfItems([
			Environment.GetFolderPath(Environment.SpecialFolder.Personal),
			Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
		]);
		switch (mode)
		{
			case "shelf":
				SeedDemoShelf();
				break;
			case "phone":
				SeedDemoPhoneFile();
				break;
			case "clipboard":
				SeedDemoClipboard();
				break;
			case "notifications":
				SeedDemoNotifications();
				break;
			case "tiles":
				SeedDemoTiles();
				break;
			case "timer":
				ToggleFocusTimer();
				ForEachCardPanel(controller => controller.MaximizedWindowMode = MaximizedIslandMode.Visible);
				break;
		}

		RunAfterDelay(GetDemoCardDelayMs(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_DELAY_MS")), () =>
		{
			_selectedHudNoticeIndex = (int)panel;
			InvalidateIsland();
		});
		if (mode == "phone")
			ScheduleDemoPhoneShare();
	}

	internal static int GetDemoCardDelayMs(string? value) =>
		int.TryParse(value, out int delayMs) && delayMs > 0 ? delayMs : 2000;

	internal static IEnumerable<(int DelayMs, CardPanel Tab)> GetDemoTabSwitches(string mode, Func<string, string?> readVariable)
	{
		if (Enum.TryParse<CardPanel>(readVariable("GLIMBAR_DEMO_TAB_TO"), ignoreCase: true, out var target))
			yield return (GetDemoCardDelayMs(readVariable("GLIMBAR_DEMO_DELAY_MS")) + 2500, target);

		if (mode == "widgets" && readVariable("GLIMBAR_DEMO_TAB_CYCLE") == "1")
		{
			yield return (4500, CardPanel.Clipboard);
			yield return (6500, CardPanel.Widgets);
		}
	}

	private void ScheduleDemoPhoneShare()
	{
		PostDemoActionAfterDelay(2800, () => _phoneShare.Open(IslandWindow, false, _uptimeStopwatch.Elapsed.TotalSeconds));
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_PHONE_ASK") == "1")
			RunAfterDelay(4300, () => _phoneShare.ShowCloseConfirm());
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

	private void SeedDemoNotifications()
	{
		var message = NoticeText.FromTextElements([
			"Sam", DemoMessage,
			"Also, could you send the slides tonight? I want to check they open on the venue's laptop before we get there."
		], "Messages");
		_noticeQueue.Enqueue(new NotificationItem(0, "Messages", "", message.Title, message.Body, null, NoticeGlyph.Message, message.Lines));
		Enqueue("Export done", "wedding_final_4k.mp4, 240.0 MB in 0:17", NoticeGlyph.Media);
		Enqueue("Script", "142 tests, 38 s, passing", NoticeGlyph.Script, "Build main");
		Enqueue("From your phone", "IMG_2041.jpg is on the shelf", NoticeGlyph.Phone);
		Enqueue("Price alert", "BTC above 70,000", NoticeGlyph.Chart);

		void Enqueue(string source, string body, NoticeGlyph glyph, string? title = null)
		{
			string app = GlimbarLocalization.Translate(source);
			_noticeQueue.Enqueue(new NotificationItem(0, app, "", title ?? app, body, null, glyph));
		}
	}

	private void SeedDemoTiles()
	{
		var now = DateTimeOffset.Now;
		TilePayload[] tiles =
		[
			new("ci", "main", "passing", "142 tests, 38 s", null, TileState.Good, 600, false, false),
			new("deploy", "Deploy", "73%", "prod, eu-west", 0.73f, TileState.Neutral, 600, false, false),
			new("errors", "Errors 5xx", "0.4%", "last 5 min", null, TileState.Warn, 600, false, false),
			new("queue", "Render queue", "12", "oldest 4 min", null, TileState.Bad, 600, false, false)
		];
		foreach (var tile in tiles)
			_tileBoard = _tileBoard.Upsert(tile, now);
	}
}
