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
	private void BuildCalendar(W w, StackPanel body, StackPanel list, ScrollViewer scroll, DispatcherTimer timer, DispatcherTimer glide)
	{
		bool chinese=Chinese;
		DateTime selected = DateTime.Today;
		int generation = 0;
		void Calendar(DateTime day)
		{
			glide.Stop();
			selected = day;
			int request = ++generation;
			body.Children.Clear();
			list.Children.Clear();
			scroll.ScrollToTop();
			var header = new DockPanel();
			void Nav(string title, Action act)
			{
				var b = Tap(title, act);
				DockPanel.SetDock(b, Dock.Right);
				header.Children.Add(b);
			}

			Nav("›", () => Calendar(day.AddMonths(1)));
			Nav(L("今天", "Today"), () => Calendar(DateTime.Today));
			Nav("‹", () => Calendar(day.AddMonths(-1)));
			header.Children.Add(Label(day.ToString(L("yyyy年 M月", "MMM yyyy"), CultureInfo.InvariantCulture), 18, true));
			body.Children.Add(header);
			var grid = new UniformGrid
			{
				Columns = 8,
				Rows = 7,
				Height = 312,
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
					weekLabel.Foreground = Ink("98BCE7");
					weekLabel.HorizontalAlignment = HorizontalAlignment.Center;
					grid.Children.Add(new Border { Child = weekLabel, BorderBrush = Ink("3B4453"), BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 5, 4, 5), ToolTip = System.Globalization.ISOWeek.GetYear(d) + L(" 年 · 第 ", " · Week ") + week + L(" 周", "") });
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
					sub.Foreground = white;
				if (chinese)
					cell.Children.Add(sub);
				b.Child = cell;
				if (d.Month != day.Month)
					b.Opacity = .36;
				if (d == DateTime.Today && d != day)
				{
					b.BorderBrush = blue;
					b.BorderThickness = new Thickness(1);
				}

				grid.Children.Add(b);
			}

			body.Children.Add(grid);
			body.Children.Add(Label(day.ToString(L("M月d日", "MMM d"), CultureInfo.InvariantCulture) + L("   ·   " + TrayCalendar.LunarText(day, true) + "   ·   第 ", "   ·   Week ") + ISOWeek.GetWeekOfYear(day) + L(" 周", ""), 13, true));
			body.Children.Add(scroll);
			var agenda = new StackPanel();
			list.Children.Add(agenda);
			agenda.Children.Add(Label(L("正在读取日程…", "Loading calendar…"), 12));
			_ = Task.Run(async () =>
			{
				var lines = new System.Collections.Generic.List<string>();
				bool available = false;
				var start = new DateTimeOffset(day);
				var end = new DateTimeOffset(day.AddDays(1));
				void Add(string title, DateTimeOffset at, bool all) => lines.Add((all ? L("全天", "All day") : at.ToLocalTime().ToString("HH:mm")) + "   " + title);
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
				_ = w.Dispatcher.BeginInvoke(new Action(() =>
				{
					if (request != generation || _trayCard != w)
						return;
					agenda.Children.Clear();
					if (!available)
						agenda.Children.Add(Label(L("Windows 日历暂不可用", "Windows calendar unavailable"), 12));
					if (lines.Count == 0 && available)
						agenda.Children.Add(Label(L("当天无日程", "No events"), 12));
					foreach (var line in lines.Distinct())
						agenda.Children.Add(Label(line, 13, true));
				}));
			});
			list.Children.Add(Label(L("全球公共假日", "World holidays"), 12));
			foreach (var group in Days.Value[day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)].GroupBy(x => x[chinese ? 3 : 4]))
				Row(list, false, group.Key.Trim(), string.Join(L("、", ", "), group.Select(x => x[chinese ? 1 : 2].Trim()).Distinct()));
			if (list.Children.Count == 2)
				list.Children.Add(Label(day.Year is < 2025 or > 2031 ? L("离线数据覆盖 2025–2031 年", "Offline dates cover 2025–2031") : L("当天暂无收录的公共假日", "No public holidays listed")));
		}
		Calendar(DateTime.Today);
		timer.Tick += (_, _) =>
		{
			var offset = scroll.VerticalOffset;
			Calendar(selected);
			scroll.ScrollToVerticalOffset(offset);
		};
		w.Closed += (_, _) => generation++;
	}
}
