using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using Windows.ApplicationModel.Appointments;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
{
	internal static FrameworkElement CreateCalendarPreview(ThemePalette theme, DateTime day, IReadOnlyList<string> agenda)
	{
		var card = new TrayCardView(theme, TrayCardKind.Calendar, new WindowIconService(), () => { });
		card.BuildCalendar(day.Date, _ => Task.FromResult(agenda), notifications: () => { });
		return card;
	}

	private async Task<IReadOnlyList<string>> ReadAgenda(DateTime day)
	{
		var lines = new List<string>();
		bool available = false;
		var start = new DateTimeOffset(day);
		var end = new DateTimeOffset(day.AddDays(1));
		void Add(string title, DateTimeOffset at, bool all) => lines.Add((all ? TrayCardView.L("全天", "All day") : at.ToLocalTime().ToString("HH:mm")) + "   " + title);
		try
		{
			var store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
			if (store != null)
			{
				var events = await store.FindAppointmentsAsync(start, end - start);
				foreach (var e in events)
					Add(e.Subject, e.StartTime, e.AllDay);
				available = true;
			}
		}
		catch (Exception)
		{
		}

		if (calendar != null)
			foreach (var e in calendar.GetEvents().Where(x => x.Start < end && x.End > start))
				Add(e.Title, e.Start, e.AllDay);
		if (!available && lines.Count == 0) lines.Add(TrayCardView.L("Windows 日历暂不可用", "Windows calendar unavailable"));
		return lines.Distinct().ToArray();
	}
}

internal sealed partial class TrayCardView
{
	internal void BuildCalendar(DateTime today, Func<DateTime, Task<IReadOnlyList<string>>> read, DispatcherTimer? timer = null,
		Action? stopScrolling = null, Action? notifications = null)
	{
		bool chinese = Chinese;
		DateTime selected = today;
		int generation = 0;
		void Calendar(DateTime day)
		{
			stopScrolling?.Invoke();
			selected = day;
			Body.Children.Clear();
			List.Children.Clear();
			Scroll.ScrollToTop();
			var header = new DockPanel();
			void Nav(string title, Action act)
			{
				var b = Tap(title, act);
				if (title == "›" || title == "‹") b.Child = Icon(title == "›" ? GlimbarIcon.ChevronRight : GlimbarIcon.ChevronLeft, 14);
				DockPanel.SetDock(b, Dock.Right);
				header.Children.Add(b);
			}

			Nav("›", () => Calendar(day.AddMonths(1)));
			Nav(L("今天", "Today"), () => Calendar(today));
			Nav("‹", () => Calendar(day.AddMonths(-1)));
			if (notifications != null)
			{
				var bell = Tap(L("通知中心", "Notifications"), notifications);
				bell.Child = Icon(GlimbarIcon.Bell, 16);
				bell.ToolTip = L("通知中心", "Notifications");
				DockPanel.SetDock(bell, Dock.Right);
				header.Children.Add(bell);
			}
			header.Children.Add(Label(day.ToString(L("yyyy年 M月", "MMM yyyy"), CultureInfo.InvariantCulture), 16, true));
			Body.Children.Add(header);
			var grid = new UniformGrid
			{
				Columns = 8,
				Rows = 7,
				Height = chinese ? 276 : 238,
				Margin = new Thickness(0, 7, 0, 7)
			};
			foreach (char c in L("周一二三四五六日", "WMTWTFSS"))
			{
				var t = Label(c.ToString(), 12);
				t.HorizontalAlignment = HorizontalAlignment.Center;
				grid.Children.Add(t);
			}

			var first = TrayCalendar.FirstCell(day);
			for (int i = 0; i < 42; i++)
			{
				var d = first.AddDays(i);
				if (i % 7 == 0)
				{
					int week = System.Globalization.ISOWeek.GetWeekOfYear(d);
					var weekLabel = Label(week.ToString("00"), 11, true);
					weekLabel.Foreground = Accent;
					weekLabel.HorizontalAlignment = HorizontalAlignment.Center;
					grid.Children.Add(new Border { Child = weekLabel, BorderBrush = Theme.RowHoverBackgroundBrush, BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 5, 4, 5), ToolTip = System.Globalization.ISOWeek.GetYear(d) + L(" 年 · 第 ", " · Week ") + week + L(" 周", "") });
				}

				var b = Tap(d.Day.ToString(), () => Calendar(d), day == d);
				var cell = new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Center
				};
				var number = (TextBlock)b.Child;
				b.Child = null;
				number.Margin = new Thickness(0);
				cell.Children.Add(number);
				var sub = Label(chinese ? TrayCalendar.LunarText(d) : "", 10);
				sub.HorizontalAlignment = HorizontalAlignment.Center;
				sub.Margin = new Thickness(0);
				if (day == d)
				{
					number.Foreground = sub.Foreground = Accent;
				}
				if (chinese)
					cell.Children.Add(sub);
				b.Child = cell;
				if (d.Month != day.Month)
					b.Opacity = .36;
				if (d == today && d != day)
				{
					b.BorderBrush = Accent;
					b.BorderThickness = new Thickness(1);
				}

				grid.Children.Add(b);
			}

			Body.Children.Add(grid);
			Body.Children.Add(Label(day.ToString(L("M月d日", "MMM d"), CultureInfo.InvariantCulture) + L("   ·   " + TrayCalendar.LunarText(day, true) + "   ·   第 ", "   ·   Week ") + ISOWeek.GetWeekOfYear(day) + L(" 周", ""), 13, true));
			Body.Children.Add(Scroll);
			List.Children.Add(Label(L("正在读取日程…", "Loading calendar…"), 12));
			RefreshAgenda(day);
		}
		async void RefreshAgenda(DateTime day)
		{
			int request = ++generation;
			var agenda = await read(day).ConfigureAwait(false);
			if (Dispatcher.CheckAccess()) Agenda(request, agenda);
			else _ = Dispatcher.BeginInvoke(new Action(() => Agenda(request, agenda)));
		}
		void Agenda(int request, IReadOnlyList<string> agenda)
		{
			if (!Active || request != generation) return;
			List.Children.Clear();
			if (agenda.Count == 0) List.Children.Add(Label(L("当天无日程", "No events"), 12));
			foreach (string line in agenda)
			{
				var row = new DockPanel { Margin = new Thickness(4, 5, 4, 1) };
				row.Children.Add(new Border { Background = Accent, Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0) });
				row.Children.Add(Label(line, 13));
				List.Children.Add(row);
			}
		}
		Calendar(today);
		if (timer != null) timer.Tick += (_, _) =>
		{
			if (today == DateTime.Today)
			{
				RefreshAgenda(selected);
				return;
			}
			today = DateTime.Today;
			Calendar(selected);
		};
	}
}
