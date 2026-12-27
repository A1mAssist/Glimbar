using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private void BuildWidgetSettings()
		{
			var panel = GetOrCreatePanel("Widgets");
			var shelf = CreateWidgetShelf(() => Latest, Update, Context);
			_clockShelf = shelf;
			panel.Children.Add(CreateSectionHeading("Clock"));
			panel.Children.Add(CreateWidgetShelfCard(shelf, WidgetTiles.Clock));
			panel.Children.Add(BuildClockSection());
			panel.Children.Add(CreateSectionHeading("Widgets"));
			panel.Children.Add(BuildSettingsSection(BuildDetailLink(Labels.OnlineWidgets, "Online widgets")));
			panel.Children.Add(shelf.SelectionStatusLabel);
			panel.Children.Add(shelf.ShelfPanel);
			foreach (var tile in WidgetListNormalizer.AllTiles)
				if (tile != WidgetTiles.Clock) shelf.ShelfPanel.Children.Add(CreateWidgetShelfCard(shelf, tile));
			panel.Children.Add(CreateSectionHeading("Desktop widgets"));
			BuildDesktopAndCalendarSettings(panel, shelf);
			shelf.RefreshShelf();
			panel.Children.Add(CreateSectionHeading("Weather"));
			panel.Children.Add(BuildWeatherSection());
			panel.Children.Add(CreateSectionHeading("Time and photo"));
			panel.Children.Add(BuildTimeAndPhotoSection());
			panel.Children.Add(CreateSectionHeading("Countdown"));
			panel.Children.Add(BuildCountdownSection());
			BuildReminderSettings();
		}

		private void BuildDesktopAndCalendarSettings(StackPanel panel, WidgetShelfSettings shelf)
		{
			panel.Children.Add(CreateGuidanceList(new Thickness(0, 0, 0, 10),
				"Drag a widget off the open island to keep it on the desktop.",
				"Drag to move. Hold Alt to skip snapping or press Esc to cancel.",
				"Drag the corner handle or scroll over it to resize; hold Alt for fine steps.",
				"Right-click a widget to reset its size, arrange all widgets, or remove it."));

			Func<bool, bool> lockToggle = Toggle((state, enabled) => state with { LockDesktopWidgets = enabled });
			_lockDesktopWidgetsRow = BuildToggleRow(Labels.LockDesktopWidgets,
				Current.LockDesktopWidgets, enabled =>
				{
					bool result = lockToggle(enabled);
					shelf.RefreshWidgetSelection(null);
					return result;
				});
			var lockSection = BuildSettingsSection(_lockDesktopWidgetsRow,
				BuildToggleRow(Labels.SnapDesktopWidgets, Current.SnapDesktopWidgets,
					Toggle((state, enabled) => state with { SnapDesktopWidgets = enabled })));
			lockSection.Margin = new Thickness(0, 0, 0, 10);
			panel.Children.Add(lockSection);

			if (Context.ArrangeDesktopWidgets != null || Context.ClearDesktopWidgets != null)
			{
				var actions = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					HorizontalAlignment = HorizontalAlignment.Left,
					Margin = new Thickness(0, 0, 0, 14)
				};
				if (Context.ArrangeDesktopWidgets is { } arrange)
				{
					var arrangeButton = shelf.ArrangeDesktopButton = CreateTextButton(Labels.ArrangeDesktopWidgets.Title, arrange);
					ToolTipService.SetShowOnDisabled(arrangeButton, true);
					RegisterSearchableSettingRow(Labels.ArrangeDesktopWidgets, arrangeButton);
					arrangeButton.Margin = new Thickness(0, 0, 10, 0);
					actions.Children.Add(arrangeButton);
				}
				if (Context.ClearDesktopWidgets is { } clearDesktopWidgets)
				{
					var clearButton = shelf.ClearDesktopButton = CreateTextButton(Labels.ClearDesktopWidgets.Title, clearDesktopWidgets);
					ToolTipService.SetShowOnDisabled(clearButton, true);
					RegisterSearchableSettingRow(Labels.ClearDesktopWidgets, clearButton);
					actions.Children.Add(clearButton);
				}
				panel.Children.Add(actions);
			}

			panel.Children.Add(CreateSectionHeading("Today and timers"));
			panel.Children.Add(BuildSettingsSection(
				BuildTextFieldRow(Labels.CalendarFeed,
					Current.CalendarIcsUrl, url => Update(current => current with { CalendarIcsUrl = url }))));
			panel.Children.Add(AddSectionSpacing(BuildSettingsSection(
				BuildNumberFieldRow(Labels.FocusMinutes, Current.FocusMinutes, 1, 180,
					minutes => Update(current => current with { FocusMinutes = minutes })),
				BuildNumberFieldRow(Labels.BreakMinutes, Current.BreakMinutes, 1, 60,
					minutes => Update(current => current with { BreakMinutes = minutes })))));
		}

		private Border BuildWeatherSection()
		{
			var location = BuildWeatherLocationRow(Labels.Place,
				Current.WeatherLocation, place =>
				{
					// A close-time lookup must not replace a location saved in the reopened window.
					if (_settingsScrollViewer != _content && (Latest.WeatherLocation, Latest.WeatherLatitude, Latest.WeatherLongitude)
						!= (Current.WeatherLocation, Current.WeatherLatitude, Current.WeatherLongitude)) return;
					CompleteSettingsChange(current => current with
					{
						WeatherLocation = place?.Label ?? "",
						WeatherLatitude = place?.Latitude,
						WeatherLongitude = place?.Longitude
					});
				});
			var temperature = BuildToggleRow(Labels.Fahrenheit, Current.WeatherFahrenheit,
				enabled =>
				{
					Update(current => current with { WeatherFahrenheit = enabled });
					if (Latest.StatsFahrenheit == null) _followWeather?.Invoke(enabled);
					return enabled;
				});
			return BuildSettingsSection(location, temperature,
				BuildOptionRow(Labels.WeatherLook,
					[("minimal", "Minimal"), ("colourful", "Colourful")],
					WeatherStyleSetting.FormatStyle(WeatherStyleSetting.ParseStyle(Current.WeatherLook)),
					choice => Update(current => current with { WeatherLook = choice })));
		}

		private WidgetShelfSettings? _clockShelf;
		private int _clockPreviewRevision;

		private void UpdateClock(Func<AppSettings, AppSettings> edit)
		{
			Update(edit);
			if (_clockShelf?.RefreshClockPreview is not { } refresh) return;
			// Preview frames come from the main thread. Wait until it has applied this edit.
			int revision = ++_clockPreviewRevision;
			RunWhenSettingsVersionAtLeast(() =>
			{
				if (_settingsScrollViewer == _content && revision == _clockPreviewRevision)
					refresh();
			});
		}

		private Border BuildClockSection()
		{
			var cities = TimeZoneCatalog.SortedCities.Select(city => city.City).ToArray();
			string[] optionalCities = [GlimbarLocalization.Translate("None"), .. cities];
			var offset = DateTimeOffset.Now.Offset;
			var primaryCity = TimeZoneCatalog.FindCity(Current.WorldClockCity, offset);

			// Let WPF create city containers when a dropdown opens, not when opening the page.
			Grid CityRow(SettingText setting, string selected, Action<string> change, bool optional = false)
			{
				var menu = CreateOptionComboBox(200);
				menu.ItemsSource = optional ? optionalCities : cities;
				menu.SelectedItem = selected;
				if (menu.SelectedIndex < 0) menu.SelectedIndex = 0;
				menu.SelectionChanged += (_, _) =>
				{
					if (menu.SelectedItem is string city) change(optional && menu.SelectedIndex == 0 ? "" : city);
				};
				return BuildSettingRow(setting, menu);
			}

			// The widget skips empty city slots. Include the displayed default when adding a city.
			AppSettings IncludePrimary(AppSettings current, string city) => city.Length == 0 ? current : current with
			{
				WorldClockCity = TimeZoneCatalog.FindCity(current.WorldClockCity, offset).City
			};

			var primary = CityRow(Labels.WorldClock, primaryCity.City,
				city => UpdateClock(current => current with { WorldClockCity = city }));
			var second = CityRow(Labels.SecondCity, Current.WorldClockCity2,
				city => UpdateClock(current => IncludePrimary(current, city) with { WorldClockCity2 = city }), optional: true);
			var third = CityRow(Labels.ThirdCity, Current.WorldClockCity3,
				city => UpdateClock(current => IncludePrimary(current, city) with { WorldClockCity3 = city }), optional: true);
			var size = BuildSliderRow(Labels.DayClockSize, Current.DayClockSize, 50, 300, value =>
				Update(current => current with
				{
					DayClockSize = DatePartFormatter.ClampSize(value),
					DesktopWidgets = current.DesktopWidgets.Select(widget => NameTagStripper.StripTag(widget.Tile) == nameof(WidgetTiles.Clock)
						? widget with { Size = null } : widget).ToList().AsReadOnly()
				}), "%");
			var layout = BuildOptionRow(Labels.DayClockStyle, DatePartFormatter.StylePresets,
				DatePartFormatter.NormalizeStyle(Current.DayClockStyle),
				key => Update(current => current with { DayClockStyle = DatePartFormatter.NormalizeStyle(key) }));
			var picker = new ColorWheelPicker(DatePartFormatter.ResolveHexColor(Current.DayClockColor) ?? "#FFFFFF",
				_primaryTextBrush, _bodyFontFamily, key => Update(current => current with { DayClockColor = DatePartFormatter.NormalizeColor(key) }));
			var color = BuildSettingRow(Labels.DayClockColour, picker);

			void ShowOptions(string style)
			{
				primary.Visibility = second.Visibility = third.Visibility = style == "world" ? Visibility.Visible : Visibility.Collapsed;
				size.Visibility = layout.Visibility = style == "date" ? Visibility.Visible : Visibility.Collapsed;
				color.Visibility = style == "world" ? Visibility.Collapsed : Visibility.Visible;
			}
			string selected = WidgetTypeRules.NormalizeClockStyle(Current.ClockStyle);
			var choice = BuildOptionRow(Labels.ClockStyle,
				[("world", "World clock"), ("analog", "Analog clock"), ("date", "Date clock")], selected, style =>
				{
					if (style == Latest.ClockStyle) return;
					UpdateClock(current => current with { ClockStyle = style });
					ShowOptions(style);
				});
			ShowOptions(selected);
			return BuildSettingsSection(choice, primary, second, third, size, layout, color);
		}

		private Border BuildTimeAndPhotoSection()
		{
			return BuildSettingsSection(
				BuildOptionRow(Labels.TimeFormat,
					[("system", "System"), ("12h", "12-hour"), ("24h", "24-hour")],
					TimeFormatSetting.GetSettingKey(TimeFormatSetting.ParseMode(Current.TimeFormat)),
					choice => UpdateClock(current => current with { TimeFormat = choice }), optionHelp: Labels.TimeFormatOptionHelp),
				BuildTextFieldRow(Labels.PhotosFolder,
					Current.PhotosFolder, path => Update(current => current with { PhotosFolder = path }), 260, normalize: path => path.Trim('"')));
		}

		private Border BuildCountdownSection()
		{
			var countdownDate = BuildTextFieldRow(Labels.CountdownDate,
				Current.CountdownDate, date => Update(current => current with { CountdownDate = date }), 140,
				normalize: date => date.Length == 0 || IsoDate.TryParse(date) != null ? date : null);

			return BuildSettingsSection(
				BuildTextFieldRow(Labels.Countdown,
					Current.CountdownTitle, title => Update(current => current with { CountdownTitle = title })),
				countdownDate);
		}

		private void BuildReminderSettings()
		{
			var panel = GetOrCreatePanel("Widgets");
			panel.Children.Add(CreateSectionHeading("Reminders"));
			panel.Children.Add(CreateTextBlock(
				"The circle among the widgets counts down to the next one. Click it for the list, where three chips add one without typing, and a tick puts one to rest.",
				_secondaryTextBrush, 11.5));
			panel.Children.Add(BuildSettingsSection(
				BuildReminderRow(),
				BuildOptionRow(Labels.ReminderSound,
					[("repeat", "Until I answer"), ("once", "Once"), ("off", "Off")], Current.ReminderSound,
					choice => Update(current => current with { ReminderSound = choice }))));
		}

		private Grid BuildReminderRow()
		{
			var editor = CreateTextBox("", 200);
			var save = CreateSaveButton("Add");
			bool saving = false;
			string? lastAttempt = null;

			void Save(Reminder reminder, string input)
			{
				// Only the main-thread snapshot can decide whether the last slot is still free.
				saving = true;
				SetSaveButtonEnabled(save, false);
				bool accepted = false;
				_commit(CreateVersionedSettingsUpdate(current =>
				{
					var updated = Context.AddReminder?.Invoke(current, reminder) ?? current;
					accepted = !ReferenceEquals(updated, current);
					return updated;
				}));
				RunWhenSettingsVersionAtLeast(() =>
				{
					saving = false;
					if (accepted && editor.Text.Trim() == input)
					{
						editor.Clear();
						ShowSaveButtonConfirmation(save, "Added");
						return;
					}
					SetSaveButtonEnabled(save, !string.IsNullOrWhiteSpace(editor.Text));
					if (!accepted)
						ShowInformationDialog(Latest, "Reminders", ReminderDialogService.ReminderListFullMessage);
				});
			}

			void Submit(bool explicitRequest)
			{
				string input = editor.Text.Trim();
				if (saving || input.Length == 0 || (!explicitRequest && lastAttempt == input))
					return;
				lastAttempt = input;
				var reminder = ReminderStore.ParseReminder(input, DateTimeOffset.Now, GlimbarLocalization.CurrentLanguage.Code,
					out bool confirm, TimeZoneInfo.Local);
				if (reminder is null)
					return;
				if (confirm)
					Context.ShowReminderEditor?.Invoke(Latest, chosen => Save(chosen, input), reminder.Text, null);
				else
					Save(reminder, input);
			}

			editor.TextChanged += (_, _) =>
			{
				lastAttempt = null;
				SetSaveButtonEnabled(save, !saving && !string.IsNullOrWhiteSpace(editor.Text));
			};
			save.Click += (_, _) => Submit(true);
			editor.KeyDown += (_, e) =>
			{
				if (e.Key != Key.Return) return;
				e.Handled = true;
				Submit(true);
			};
			editor.LostKeyboardFocus += (_, e) =>
			{
				if (e.NewFocus != save) Submit(false);
			};
			RegisterDeferredAction(() => Submit(false));
			return BuildSettingRow(Labels.RemindMe,
				BuildInlineEditorWithSave(editor, save));
		}
}
