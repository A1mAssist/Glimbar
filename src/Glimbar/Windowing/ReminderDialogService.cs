using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal sealed class ReminderDialogService
{
	internal const string ReminderListFullMessage = "The reminder list is full. Complete a reminder before adding another.";
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private Window? _reminderEditorWindow;

	internal ReminderDialogService(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
		WindowIconService icons, WindowControlFactory controls)
	{
		_uiThread = uiThread;
		_theme = theme;
		_chrome = chrome;
		_icons = icons;
		_controls = controls;
	}

	internal void ShowReminderEditor(AppSettings settings, Action<Reminder> onSave, string initialText = "", Action? onClosed = null)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
		{
			_theme.ApplyThemeSettings(settings);
			if (_reminderEditorWindow is { IsVisible: true })
			{
				UiThreadService.ActivateWindow(_reminderEditorWindow);
			}
			else
			{
				_reminderEditorWindow = CreateReminderEditorWindow(onSave, initialText);
				if (onClosed != null)
				{
					_reminderEditorWindow.Closed += delegate
					{
						onClosed();
					};
				}
				UiThreadService.ActivateWindow(_reminderEditorWindow);
			}
		}));
	}

	private Window CreateReminderEditorWindow(Action<Reminder> onSave, string initialText = "")
	{
		var now = DateTimeOffset.Now;
		var initialTime = now.AddMinutes(30).ToLocalTime();
		var dateOptions = Enumerable.Range(0, 14).Select(offset => now.Date.AddDays(offset)).ToArray();
		var reminderEditor = new ReminderEditor
		{
			Owner = this,
			OnSave = onSave,
			ScheduledAt = initialTime,
			Repeat = ReminderRepeat.None,
			ReminderTextBox = _controls.CreateTextBox(initialText, 0.0),
			TextPlaceholder = new TextBlock
			{
				Text = GlimbarLocalization.Translate("Remind me to…"),
				Foreground = _theme.SecondaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 15.0,
				Margin = new Thickness(15.0, 0.0, 0.0, 0.0),
				VerticalAlignment = VerticalAlignment.Center,
				IsHitTestVisible = false
			},
			DateSelector = _controls.CreateOptionComboBox(dateOptions.Select((DateTime date) => (date.ToString("yyyy-MM-dd"), FormatRelativeDate(date, now.Date))).ToArray(), initialTime.Date.ToString("yyyy-MM-dd"), 0.0),
			HourSelector = _controls.CreateOptionComboBox((from hour in Enumerable.Range(1, 12)
														   select (hour.ToString(), hour.ToString())).ToArray(), "9", 0.0),
			MinuteSelector = _controls.CreateOptionComboBox((from minuteStep in Enumerable.Range(0, 12)
															 select ((minuteStep * 5).ToString("00"), (minuteStep * 5).ToString("00"))).ToArray(), "00", 0.0),
			PeriodSelector = _controls.CreateOptionComboBox(Array.AsReadOnly<(string, string)>(new (string, string)[2]
			{
				("AM", GlimbarLocalization.Translate("AM")),
				("PM", GlimbarLocalization.Translate("PM"))
			}), "AM", 0.0),
			CustomTimeGrid = new Grid
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
				Visibility = Visibility.Collapsed
			},
			ScheduleSummary = new TextBlock
			{
				Foreground = _theme.PrimaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 13.0,
				FontWeight = FontWeights.SemiBold,
				TextWrapping = TextWrapping.Wrap
			},
			ScheduleDetail = new TextBlock
			{
				Foreground = _theme.SecondaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 11.5,
				TextWrapping = TextWrapping.Wrap,
				Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
			},
			SaveButton = _controls.CreateTextButton("Set reminder"),
			TimePresetButtons = [],
			RepeatButtons = [],
			Dialog = new Window
			{
				Title = GlimbarLocalization.Translate("New reminder"),
				Width = 440.0,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = _icons.GetApplicationIcon()
			}
		};
		reminderEditor.ReminderTextBox.Width = double.NaN;
		reminderEditor.ReminderTextBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		reminderEditor.ReminderTextBox.FontSize = 15.0;
		reminderEditor.ReminderTextBox.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		Grid textInputGrid = new Grid();
		textInputGrid.Children.Add(reminderEditor.ReminderTextBox);
		textInputGrid.Children.Add(reminderEditor.TextPlaceholder);
		double[] columnWeights = new double[4] { 2.2, 1.0, 1.0, 1.0 };
		foreach (double value in columnWeights)
		{
			reminderEditor.CustomTimeGrid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(value, GridUnitType.Star)
			});
		}
		int columnIndex = 0;
		ComboBox[] timeSelectors = new ComboBox[4] { reminderEditor.DateSelector, reminderEditor.HourSelector, reminderEditor.MinuteSelector, reminderEditor.PeriodSelector };
		foreach (ComboBox comboBox in timeSelectors)
		{
			comboBox.Width = double.NaN;
			comboBox.HorizontalAlignment = HorizontalAlignment.Stretch;
			comboBox.Margin = new Thickness((columnIndex != 0) ? 6 : 0, 0.0, 0.0, 0.0);
			Grid.SetColumn(comboBox, columnIndex++);
			reminderEditor.CustomTimeGrid.Children.Add(comboBox);
		}
		(string, Func<DateTimeOffset>?)[] timePresets = new (string, Func<DateTimeOffset>?)[6]
		{
			(GlimbarLocalization.Translate("In 10 min"), () => DateTimeOffset.Now.AddMinutes(10.0).ToLocalTime()),
			(GlimbarLocalization.Translate("In 30 min"), () => DateTimeOffset.Now.AddMinutes(30.0).ToLocalTime()),
			(GlimbarLocalization.Translate("In 1 hour"), () => DateTimeOffset.Now.AddHours(1.0).ToLocalTime()),
			(GlimbarLocalization.Translate("This evening"), () => GetNextReminderTime(DateTimeOffset.Now)),
			(GlimbarLocalization.Translate("Tomorrow morning"), () => ReminderStore.NextMorning(DateTimeOffset.Now, 9, TimeZoneInfo.Local)),
			(GlimbarLocalization.Translate("Pick a time"), null)
		};
		WrapPanel timePresetPanel = new WrapPanel();
		foreach (var (presetLabel, getPresetTime) in timePresets)
		{
			Border? presetButton = null;
			presetButton = CreateReminderPill(presetLabel, () =>
			{
				foreach (Border presetPill in reminderEditor.TimePresetButtons)
				{
					SetPillSelected(presetPill, presetPill == presetButton);
				}
				if (getPresetTime == null)
				{
					reminderEditor.SelectCustomTime(reminderEditor.ScheduledAt);
					reminderEditor.CustomTimeGrid.Visibility = Visibility.Visible;
				}
				else
				{
					reminderEditor.CustomTimeGrid.Visibility = Visibility.Collapsed;
					reminderEditor.ScheduledAt = getPresetTime();
				}
				reminderEditor.RefreshPreview();
				reminderEditor.ReminderTextBox.Focus();
			});
			reminderEditor.TimePresetButtons.Add(presetButton);
			timePresetPanel.Children.Add(presetButton);
		}
		SetPillSelected(reminderEditor.TimePresetButtons[1], true);
		WrapPanel repeatPanel = new WrapPanel();
		(string, ReminderRepeat)[] repeatOptions = new (string, ReminderRepeat)[4]
		{
			(GlimbarLocalization.Translate("Once"), ReminderRepeat.None),
			(GlimbarLocalization.Translate("Every day"), ReminderRepeat.Daily),
			(GlimbarLocalization.Translate("Weekdays"), ReminderRepeat.Weekdays),
			(GlimbarLocalization.Translate("Every week"), ReminderRepeat.Weekly)
		};
		foreach (var (repeatLabel, repeat) in repeatOptions)
		{
			Border? repeatButton = null;
			repeatButton = CreateReminderPill(repeatLabel, () =>
			{
				foreach (Border repeatPill in reminderEditor.RepeatButtons)
				{
					SetPillSelected(repeatPill, repeatPill == repeatButton);
				}
				reminderEditor.Repeat = repeat;
				reminderEditor.RefreshPreview();
			});
			reminderEditor.RepeatButtons.Add(repeatButton);
			repeatPanel.Children.Add(repeatButton);
		}
		SetPillSelected(reminderEditor.RepeatButtons[0], true);
		foreach (var selector in timeSelectors)
			selector.SelectionChanged += reminderEditor.OnTimeSelectionChanged;
		reminderEditor.ReminderTextBox.TextChanged += reminderEditor.OnReminderTextChanged;
		reminderEditor.SaveButton.Background = _theme.AccentBrush;
		reminderEditor.SaveButton.Foreground = _theme.OnAccentTextBrush;
		reminderEditor.SaveButton.FontWeight = FontWeights.SemiBold;
		reminderEditor.SaveButton.Template = _theme.CreateTourButtonTemplate();
		reminderEditor.SaveButton.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		reminderEditor.SaveButton.Click += reminderEditor.OnSaveClick;
		Button cancelButton = _controls.CreateTextButton("Cancel", reminderEditor.CloseDialog);
		cancelButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		cancelButton.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		reminderEditor.ReminderTextBox.KeyDown += reminderEditor.OnReminderKeyDown;
		reminderEditor.Dialog.KeyDown += reminderEditor.OnDialogKeyDown;
		reminderEditor.Dialog.Closed += delegate
		{
			_reminderEditorWindow = null;
		};
		Border reminderIcon = new Border
		{
			Width = 34.0,
			Height = 34.0,
			CornerRadius = new CornerRadius(17.0),
			Background = _theme.AccentBrush,
			Child = _controls.CreateGlimbarIconShape(GlimbarIcon.Bell, 16.0, _theme.OnAccentTextBrush, true),
			Margin = new Thickness(0.0, 0.0, 12.0, 0.0)
		};
		StackPanel titleText = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Children =
			{
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("New reminder"),
					Foreground = _theme.PrimaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 17.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(1.0, 0.0, 0.0, 0.0)
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("The island tells you when it's time."),
					Foreground = _theme.SecondaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 11.5,
					Margin = new Thickness(1.0, 1.0, 0.0, 0.0)
				}
			}
		};
		DockPanel titleBar = new DockPanel
		{
			Margin = new Thickness(0.0, 0.0, 0.0, 16.0),
			Background = Brushes.Transparent,
			LastChildFill = true
		};
		DockPanel.SetDock(reminderIcon, Dock.Left);
		titleBar.Children.Add(reminderIcon);
		titleBar.Children.Add(titleText);
		titleBar.MouseLeftButtonDown += reminderEditor.OnTitleMouseDown;
		Border schedulePreview = new Border
		{
			Background = _theme.RowHoverBackgroundBrush,
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(14.0, 10.0, 14.0, 10.0),
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
			Child = new StackPanel
			{
				Children =
				{
					reminderEditor.ScheduleSummary,
					reminderEditor.ScheduleDetail
				}
			}
		};
		StackPanel dialogActions = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0)
		};
		dialogActions.Children.Add(cancelButton);
		dialogActions.Children.Add(reminderEditor.SaveButton);
		StackPanel dialogContent = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				titleBar,
				textInputGrid,
				CreateSectionLabel(GlimbarLocalization.Translate("When")),
				timePresetPanel,
				reminderEditor.CustomTimeGrid,
				CreateSectionLabel(GlimbarLocalization.Translate("Repeat")),
				repeatPanel,
				schedulePreview,
				dialogActions
			}
		};
		_chrome.ConfigureDialogWindow(reminderEditor.Dialog, dialogContent, 20.0, false, true);
		reminderEditor.Dialog.SourceInitialized += reminderEditor.OnSourceInitialized;
		reminderEditor.Dialog.Loaded += reminderEditor.OnLoaded;
		return reminderEditor.Dialog;
	}

	private TextBlock CreateSectionLabel(string text)
	{
		return new TextBlock
		{
			Text = text,
			Foreground = _theme.SecondaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 11.5,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(2.0, 16.0, 0.0, 8.0)
		};
	}

	private Border CreateReminderPill(string label, Action onClick)
	{
		Border pill = new Border
		{
			CornerRadius = new CornerRadius(15.0),
			Padding = new Thickness(13.0, 6.0, 13.0, 6.0),
			Margin = new Thickness(0.0, 0.0, 6.0, 6.0),
			Cursor = Cursors.Hand,
			Child = new TextBlock
			{
				Text = label,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 12.5
			}
		};
		SetPillSelected(pill, false);
		pill.MouseLeftButtonUp += delegate
		{
			onClick();
		};
		pill.MouseEnter += delegate
		{
			if (pill.Tag is not true)
			{
				pill.Background = _theme.ControlBorderBrush;
			}
		};
		pill.MouseLeave += delegate
		{
			if (pill.Tag is not true)
			{
				pill.Background = _theme.RowHoverBackgroundBrush;
			}
		};
		return pill;
	}

	private void SetPillSelected(Border button, bool selected)
	{
		button.Tag = selected;
		button.Background = (selected ? _theme.AccentBrush : _theme.RowHoverBackgroundBrush);
		button.BorderBrush = (selected ? _theme.AccentBrush : _theme.ControlBorderBrush);
		button.BorderThickness = new Thickness(1.0);
		if (button.Child is TextBlock textBlock)
		{
			textBlock.Foreground = (selected ? _theme.OnAccentTextBrush : _theme.PrimaryTextBrush);
			textBlock.FontWeight = (selected ? FontWeights.SemiBold : FontWeights.Normal);
		}
	}

	private static DateTimeOffset GetNextReminderTime(DateTimeOffset now)
	{
		var evening = ReminderStore.ToDateTimeOffset(now.Date.AddHours(18), TimeZoneInfo.Local);
		return evening > now.AddMinutes(5) ? evening : ReminderStore.NextMorning(now, 18, TimeZoneInfo.Local);
	}

	private static string FormatRelativeDate(DateTime date, DateTime today)
	{
		return (date - today).Days switch
		{
			0 => GlimbarLocalization.Translate("Today"),
			1 => GlimbarLocalization.Translate("Tomorrow"),
			_ => date.ToString("ddd d MMM"),
		};
	}

	private static string FormatRelativeDuration(TimeSpan duration)
	{
		double totalMinutes = duration.TotalMinutes;
		if (!(totalMinutes < 60.0))
		{
			if (totalMinutes < 1440.0)
			{
				return (duration.Minutes == 0) ? GlimbarLocalization.TranslateFormat("{0} h", duration.Hours) : GlimbarLocalization.TranslateFormat("{0} h {1} min", (int)duration.TotalHours, duration.Minutes);
			}
			return GlimbarLocalization.TranslateFormat("{0} days", (int)Math.Round(duration.TotalDays));
		}
		return GlimbarLocalization.TranslateFormat("{0} min", (int)Math.Ceiling(duration.TotalMinutes));
	}

	private sealed class ReminderEditor
	{
		internal required ReminderDialogService Owner;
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
			DateTime selectedDate = (DateTime.TryParse(Owner._controls.GetComboBoxValue(DateSelector), out var parsedDate) ? parsedDate.Date : DateTimeOffset.Now.Date);
			int hour = (int.TryParse(Owner._controls.GetComboBoxValue(HourSelector), out var parsedHour) ? (parsedHour % 12) : 9);
			int minute = (int.TryParse(Owner._controls.GetComboBoxValue(MinuteSelector), out var parsedMinute) ? parsedMinute : 0);
			if (Owner._controls.GetComboBoxValue(PeriodSelector) == "PM")
			{
				hour += 12;
			}
			return selectedDate.AddHours(hour).AddMinutes(minute);
		}

		internal void SelectCustomTime(DateTimeOffset time)
		{
			DateTimeOffset adjustedTime = time.AddMinutes(4.0).AddSeconds(-time.Second);
			Owner._controls.SelectComboBoxValue(DateSelector, adjustedTime.Date.ToString("yyyy-MM-dd"));
			Owner._controls.SelectComboBoxValue(HourSelector, ((adjustedTime.Hour % 12 == 0) ? 12 : (adjustedTime.Hour % 12)).ToString());
			Owner._controls.SelectComboBoxValue(MinuteSelector, (adjustedTime.Minute / 5 * 5).ToString("00"));
			Owner._controls.SelectComboBoxValue(PeriodSelector, (adjustedTime.Hour < 12) ? "AM" : "PM");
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

		internal void OnTimeSelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshPreview();
		internal void OnReminderTextChanged(object sender, TextChangedEventArgs e) => RefreshPreview();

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

		internal void OnSaveClick(object sender, RoutedEventArgs e) => SaveReminder();
		internal void CloseDialog() => Dialog.Close();

		internal void OnReminderKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
				SaveReminder();
		}

		internal void OnDialogKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
				Dialog.Close();
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => Owner._chrome.TryDragWindow(Dialog);
		internal void OnSourceInitialized(object? _, EventArgs e) => Owner._icons.ApplyProcessWindowIcons(Dialog);

		internal void OnLoaded(object sender, RoutedEventArgs e)
		{
			ReminderTextBox.Focus();
			ReminderTextBox.CaretIndex = ReminderTextBox.Text.Length;
			RefreshPreview();
		}
	}
}
