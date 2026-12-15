using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class ReminderEditor
	{
		public required ComboBox DateSelector;

		public required ComboBox HourSelector;

		public required ComboBox MinuteSelector;

		public required ComboBox PeriodSelector;

		public required TextBlock TextPlaceholder;

		public required TextBox ReminderTextBox;

		public required Grid CustomTimeGrid;

		public DateTimeOffset ScheduledAt;

		public required TextBlock ScheduleSummary;

		public required TextBlock ScheduleDetail;

		public required Button SaveButton;

		public ReminderRepeat Repeat;

		public required List<Border> TimePresetButtons;

		public required List<Border> RepeatButtons;

		public required Action<Reminder> OnSave;

		public required Window Dialog;

		private DateTime ReadSelectedWallTime()
		{
			DateTime selectedDate = (DateTime.TryParse(IslandWindowHost.GetComboBoxValue(DateSelector), out var parsedDate) ? parsedDate.Date : DateTimeOffset.Now.Date);
			int hour = (int.TryParse(IslandWindowHost.GetComboBoxValue(HourSelector), out var parsedHour) ? (parsedHour % 12) : 9);
			int minute = (int.TryParse(IslandWindowHost.GetComboBoxValue(MinuteSelector), out var parsedMinute) ? parsedMinute : 0);
			if (IslandWindowHost.GetComboBoxValue(PeriodSelector) == "PM")
			{
				hour += 12;
			}
			return selectedDate.AddHours(hour).AddMinutes(minute);
		}

		internal void SelectCustomTime(DateTimeOffset time)
		{
			DateTimeOffset adjustedTime = time.AddMinutes(4.0).AddSeconds(-time.Second);
			IslandWindowHost.SelectComboBoxValue(DateSelector, adjustedTime.Date.ToString("yyyy-MM-dd"));
			IslandWindowHost.SelectComboBoxValue(HourSelector, ((adjustedTime.Hour % 12 == 0) ? 12 : (adjustedTime.Hour % 12)).ToString());
			IslandWindowHost.SelectComboBoxValue(MinuteSelector, (adjustedTime.Minute / 5 * 5).ToString("00"));
			IslandWindowHost.SelectComboBoxValue(PeriodSelector, (adjustedTime.Hour < 12) ? "AM" : "PM");
		}

		internal void RefreshPreview()
		{
			TextPlaceholder.Visibility = ((ReminderTextBox.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
			if (CustomTimeGrid.Visibility == Visibility.Visible)
			{
				ScheduledAt = ReminderStore.ToDateTimeOffset(ReadSelectedWallTime(), TimeZoneInfo.Local);
			}
			TimeSpan timeRemaining = ScheduledAt - DateTimeOffset.Now;
			if (timeRemaining <= TimeSpan.Zero)
			{
				ScheduleSummary.Text = GlimbarLocalization.Translate("That time has passed");
				ScheduleDetail.Text = GlimbarLocalization.Translate("Pick a later one.");
				SaveButton.IsEnabled = false;
				return;
			}
			string dateLabel;
			if (ScheduledAt.Date == DateTimeOffset.Now.Date)
			{
				dateLabel = GlimbarLocalization.Translate("Today");
			}
			else
			{
				dateLabel = ((ScheduledAt.Date == DateTimeOffset.Now.Date.AddDays(1.0)) ? GlimbarLocalization.Translate("Tomorrow") : ScheduledAt.ToString("ddd d MMM"));
			}
			ScheduleSummary.Text = GlimbarLocalization.TranslateFormat("{0} at {1}", dateLabel, global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(ScheduledAt));
			string repeatDescription = Repeat switch
			{
				ReminderRepeat.Daily => GlimbarLocalization.Translate("then every day"),
				ReminderRepeat.Weekdays => GlimbarLocalization.Translate("then every weekday"),
				ReminderRepeat.Weekly => GlimbarLocalization.TranslateFormat("then every {0}", ScheduledAt.ToString("dddd")),
				_ => "",
			};
			string duration = FormatRelativeDuration(timeRemaining);
			ScheduleDetail.Text = repeatDescription.Length > 0
				? GlimbarLocalization.TranslateFormat("In {0}, {1}", duration, repeatDescription)
				: GlimbarLocalization.TranslateFormat("Reminder in {0}", duration);
			SaveButton.IsEnabled = true;
		}

		internal void OnTimeSelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			RefreshPreview();
		}

		internal void OnReminderTextChanged(object sender, TextChangedEventArgs e)
		{
			RefreshPreview();
		}

		internal void SaveReminder()
		{
			DateTime wall = ScheduledAt.LocalDateTime;
			if (CustomTimeGrid.Visibility == Visibility.Visible)
			{
				wall = ReadSelectedWallTime();
				ScheduledAt = ReminderStore.ToDateTimeOffset(wall, TimeZoneInfo.Local);
			}
			if (ScheduledAt <= DateTimeOffset.Now)
			{
				RefreshPreview();
				return;
			}
			string reminderText = ReminderTextBox.Text.Trim();
			var reminder = Reminder.Create(reminderText.Length > 0 ? reminderText : GlimbarLocalization.Translate("Reminder"), ScheduledAt, Repeat);
			if (Repeat != ReminderRepeat.None)
			{
				reminder.RepeatAtLocalTime = TimeOnly.FromDateTime(wall);
				reminder.TimeZoneId = TimeZoneInfo.Local.Id;
			}
			OnSave(reminder);
			Dialog.Close();
		}

		internal void OnSaveClick(object sender, RoutedEventArgs e)
		{
			SaveReminder();
		}

		internal void CloseDialog()
		{
			Dialog.Close();
		}

		internal void OnReminderKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				SaveReminder();
			}
		}

		internal void OnDialogKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				Dialog.Close();
			}
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			TryDragWindow(Dialog);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(Dialog);
		}

		internal void OnLoaded(object sender, RoutedEventArgs e)
		{
			ReminderTextBox.Focus();
			ReminderTextBox.CaretIndex = ReminderTextBox.Text.Length;
			RefreshPreview();
		}
	}
}
