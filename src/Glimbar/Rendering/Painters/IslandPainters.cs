using System.Collections.Generic;

namespace Glimbar.Rendering.Painters;

// Composition and lifecycle registry for renderer-owned component painters.
internal sealed class IslandPainters
{
	private readonly List<IslandPainterBase> _lifecycle = new();

	internal ProxyPainter Proxy { get; } = new();
	internal NoteWidgetPainter Note { get; }
	internal TodoWidgetPainter Todo { get; }
	internal PhotoWidgetPainter Photo { get; }
	internal CalculatorWidgetPainter Calculator { get; }
	internal TextWidgetPainter Text { get; }
	internal AppTimeWidgetPainter AppTime { get; }
	internal ClockWidgetPainter Clock { get; }
	internal CalendarWidgetPainter Calendar { get; }
	internal WeatherPainter Weather { get; }
	internal AgentsPainter Agents { get; }
	internal IdlePainter Idle { get; }
	internal LauncherPainter Launcher { get; }
	internal PerformanceOverlayPainter Overlay { get; }
	internal TilesPainter Tiles { get; }
	internal ControlsPainter Controls { get; }
	internal CallsPainter Calls { get; }
	internal LiveActivitiesPainter LiveActivities { get; }
	internal CapturesPainter Captures { get; }
	internal ScrollingPainter Scrolling { get; }
	internal ShelfPainter Shelf { get; }
	internal ClipboardPainter Clipboard { get; }
	internal NotificationPainter Notification { get; }
	internal NetworkWidgetPainter Network { get; }
	internal CurrencyWidgetPainter Currency { get; }
	internal BatteryWidgetPainter Battery { get; }
	internal FocusTimerPainter FocusTimer { get; }
	internal StatsWidgetPainter Stats { get; }
	internal RemindersPainter Reminders { get; }
	internal TickerPainter Ticker { get; }
	internal AmbiencePainter Ambience { get; }
	internal ProgressPainter Progress { get; }
	internal HudPainter Hud { get; }
	internal ControlsChromePainter ControlsChrome { get; }
	internal PanelTabsPainter PanelTabs { get; }
	internal CompanionPainter Companion { get; }
	internal WidgetPainter Widget { get; }
	internal MediaPainter Media { get; }

	internal IslandPainters(IIslandPaintContext context)
	{
		Note = new NoteWidgetPainter(context);
		Todo = new TodoWidgetPainter(context);
		Photo = new PhotoWidgetPainter(context);
		Calculator = new CalculatorWidgetPainter(context);
		Text = new TextWidgetPainter(context);
		AppTime = new AppTimeWidgetPainter(context);
		Clock = new ClockWidgetPainter(context);
		Calendar = new CalendarWidgetPainter(context);
		Weather = new WeatherPainter(context);
		Agents = new AgentsPainter(context);
		Idle = new IdlePainter(context);
		Launcher = new LauncherPainter(context);
		Overlay = new PerformanceOverlayPainter(context);
		Tiles = new TilesPainter(context);
		Controls = new ControlsPainter(context);
		Calls = new CallsPainter(context, Controls);
		LiveActivities = new LiveActivitiesPainter(context, Agents);
		Captures = new CapturesPainter(context);
		Scrolling = new ScrollingPainter(context);
		Shelf = new ShelfPainter(context, Scrolling);
		Clipboard = new ClipboardPainter(context, Scrolling);
		Notification = new NotificationPainter(context, Scrolling, Agents);
		Network = new NetworkWidgetPainter(context);
		Currency = new CurrencyWidgetPainter(context);
		Battery = new BatteryWidgetPainter(context);
		FocusTimer = new FocusTimerPainter(context);
		Stats = new StatsWidgetPainter(context);
		Reminders = new RemindersPainter(context);
		Ticker = new TickerPainter(context);
		Ambience = new AmbiencePainter(context);
		Progress = new ProgressPainter(context);
		Hud = new HudPainter(context, Reminders, LiveActivities);
		ControlsChrome = new ControlsChromePainter(context);
		PanelTabs = new PanelTabsPainter(context);
		Companion = new CompanionPainter(context, Agents, Idle, LiveActivities);
		Widget = new WidgetPainter(context, this);
		Media = new MediaPainter(context);
		_lifecycle.Add(Note);
		_lifecycle.Add(Todo);
		_lifecycle.Add(Photo);
		_lifecycle.Add(Calculator);
		_lifecycle.Add(Text);
		_lifecycle.Add(AppTime);
		_lifecycle.Add(Clock);
		_lifecycle.Add(Calendar);
		_lifecycle.Add(Weather);
		_lifecycle.Add(Agents);
		_lifecycle.Add(Idle);
		_lifecycle.Add(Launcher);
		_lifecycle.Add(Overlay);
		_lifecycle.Add(Tiles);
		_lifecycle.Add(Controls);
		_lifecycle.Add(Calls);
		_lifecycle.Add(LiveActivities);
		_lifecycle.Add(Captures);
		_lifecycle.Add(Scrolling);
		_lifecycle.Add(Shelf);
		_lifecycle.Add(Clipboard);
		_lifecycle.Add(Notification);
		_lifecycle.Add(Network);
		_lifecycle.Add(Currency);
		_lifecycle.Add(Battery);
		_lifecycle.Add(FocusTimer);
		_lifecycle.Add(Stats);
		_lifecycle.Add(Reminders);
		_lifecycle.Add(Ticker);
		_lifecycle.Add(Ambience);
		_lifecycle.Add(Progress);
		_lifecycle.Add(Hud);
		_lifecycle.Add(ControlsChrome);
		_lifecycle.Add(PanelTabs);
		_lifecycle.Add(Companion);
		_lifecycle.Add(Widget);
		_lifecycle.Add(Media);
	}

	internal void ResetCaches(bool releaseSurfaces)
	{
		foreach (IslandPainterBase painter in _lifecycle)
			painter.ResetCaches(releaseSurfaces);
	}

	internal void DisposeResources()
	{
		foreach (IslandPainterBase painter in _lifecycle)
			painter.DisposeResources();
	}
}
