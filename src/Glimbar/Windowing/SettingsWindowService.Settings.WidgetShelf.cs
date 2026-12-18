using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Image = System.Windows.Controls.Image;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private (string Name, string Description) GetWidgetInfo(WidgetTiles tile)
	{
		return tile switch
		{
			WidgetTiles.Date => ("Today", "The date and your next events."),
			WidgetTiles.Timer => ("Focus timer", "A Pomodoro timer you start on the island."),
			WidgetTiles.Weather => ("Weather", "Now, and today's high and low."),
			WidgetTiles.Stats => ("System stats", "CPU, GPU and memory as they move."),
			WidgetTiles.Clock => ("Clock", "Click the card for the island or the monitor icon for the desktop."),
			WidgetTiles.Todo => ("To do", "A short list you tick off."),
			WidgetTiles.Photos => ("Photos", "Your pictures, a new one every half minute."),
			WidgetTiles.Battery => ("Batteries", "This PC, headphones, mouse and more."),
			WidgetTiles.PlainWeather => ("Plain weather", "The temperature, the sky and today's high and low. On the desktop, just the words."),
			WidgetTiles.Text => ("Text", "Your own words in spiked chrome letters. On the desktop, just the words. Click it to change them."),
			WidgetTiles.Note => ("Note", "A sticky note. Click it to write."),
			WidgetTiles.Countdown => ("Countdown", "Days left until a date you set: a trip, an exam, a launch."),
			WidgetTiles.Calculator => ("Calculator", "Sums, percentages and conversions. Click it to type."),
			WidgetTiles.Currency => ("Currency rates", "Today's rates and how they moved this week."),
			WidgetTiles.Website => ("Website check", "Whether your sites are up, and how fast they answer."),
			WidgetTiles.Ping => ("Ping", "Your connection's delay, jitter and lost packets, live."),
			WidgetTiles.PlayTime => ("Play time", "How long you've played today, and which games."),
			WidgetTiles.ScreenTime => ("Screen time", "Time in each app today, counted on your PC only."),
			WidgetTiles.Air => ("Air quality", "The air where you are: AQI and PM2.5 from the CAMS model; may differ from local monitoring stations."),
			WidgetTiles.Sun => ("Sun and moon", "Sunrise, sunset, daylight and tonight's moon."),
			WidgetTiles.Progress => ("Progress", "How much of today, the week, the month and the year has gone."),
			WidgetTiles.MusicCover => ("Music cover", "The song playing as its big cover, with its title, a progress line and play and skip buttons."),
			WidgetTiles.MusicRecord => ("Spinning record", "The song playing as a record that turns while it plays, with its title and buttons beside it."),
			WidgetTiles.Proxy => ("Proxy", "Live proxy mode, node delay and traffic."),
			_ => (tile.ToString(), ""),
		};
	}

	internal IReadOnlyList<DesktopWidget> ToggleWidget(IReadOnlyList<DesktopWidget> widgets, WidgetTiles tile,
		string? clockStyle = null, int dayClockSize = DatePartFormatter.DefaultTileSize)
	{
		if (!WidgetListNormalizer.AllTiles.Contains(tile)) return widgets;
		string tileName = tile.ToString();
		bool enabled = widgets.Any(widget => NameTagStripper.StripTag(widget.Tile) == tileName);
		if (enabled)
			return RemoveWidgetInstances(widgets, tileName);

		if (!_widgetPlacementService.TryGetPrimaryWorkAreaDip(out WidgetRect area))
			area = new WidgetRect(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Top,
				SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
		nint primaryMonitor = _widgetPlacementService.GetPrimaryMonitorHandle();
		var occupied = new List<WidgetRect>();
		foreach (DesktopWidget widget in widgets)
		{
			if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widget.Tile), out WidgetTiles existingTile))
				continue;
			WidgetTiles display = WidgetTypeRules.ForDisplay(existingTile, clockStyle);
			int size = WidgetSizeRules.ResolveSize(display, widget.Size, dayClockSize);
			WidgetRect rect;
			if (!_widgetPlacementService.TryGetTileRectDip(widget.Tile, out rect))
			{
				var (width, height) = WidgetLayoutEngine.EstimateSize(display, size, dayClockSize);
				rect = new WidgetRect(widget.X, widget.Y, width, height);
			}
			if (_widgetPlacementService.GetMonitorHandleAt(rect.CenterX, rect.CenterY) == primaryMonitor)
				occupied.Add(rect);
		}
		var newSize = _widgetPlacementService.GetNominalWidgetSize(tile, clockStyle, null, dayClockSize);
		var (x, y) = WidgetLayoutEngine.FindFreeSpot(area, occupied, newSize.Width, newSize.Height);
		return Array.AsReadOnly<DesktopWidget>([.. widgets, new DesktopWidget(tileName, x, y)]);
	}

	private IReadOnlyList<DesktopWidget> RemoveWidgetInstances(IReadOnlyList<DesktopWidget> widgets, string tileName) =>
		widgets.Where(widget => NameTagStripper.StripTag(widget.Tile) != tileName).ToList().AsReadOnly();

	private Popup ShowTooltipPopup(FrameworkElement anchor, string text)
	{
		Popup tooltip = new Popup
		{
			PlacementTarget = anchor,
			Placement = PlacementMode.Center,
			AllowsTransparency = true,
			PopupAnimation = PopupAnimation.Fade,
			StaysOpen = true,
			Child = new Border
			{
				Background = _windowSurfaceBrush,
				BorderBrush = _accentBrush,
				BorderThickness = new Thickness(1.5),
				CornerRadius = new CornerRadius(12.0),
				Padding = new Thickness(14.0, 10.0, 14.0, 10.0),
				MaxWidth = 250.0,
				Child = new TextBlock
				{
					Text = text,
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 12.5,
					FontWeight = FontWeights.SemiBold,
					TextWrapping = TextWrapping.Wrap,
					TextAlignment = TextAlignment.Center
				}
			}
		};
		DispatcherTimer tooltipTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(4.0)
		};
		Window? ownerWindow = Window.GetWindow(anchor);
		void CloseTooltip(object? sender, EventArgs args) => tooltip.IsOpen = false;
		tooltipTimer.Tick += CloseTooltip;
		if (ownerWindow is not null)
			ownerWindow.Deactivated += CloseTooltip;
		tooltip.Closed += (_, _) =>
		{
			tooltipTimer.Stop();
			tooltipTimer.Tick -= CloseTooltip;
			if (ownerWindow is not null)
				ownerWindow.Deactivated -= CloseTooltip;
		};
		tooltip.IsOpen = true;
		tooltipTimer.Start();
		return tooltip;
	}

	private GlimbarIcon GetWidgetIcon(WidgetTiles tile)
	{
		switch (tile)
		{
			case WidgetTiles.Date:
				return GlimbarIcon.Calendar;
			case WidgetTiles.Timer:
				return GlimbarIcon.Timer;
			case WidgetTiles.Weather:
				return GlimbarIcon.CloudSun;
			case WidgetTiles.Stats:
				return GlimbarIcon.Cpu;
			case WidgetTiles.Clock:
				return GlimbarIcon.Clock;
			case WidgetTiles.Todo:
				return GlimbarIcon.Check;
			case WidgetTiles.Photos:
				return GlimbarIcon.Image;
			case WidgetTiles.Battery:
				return GlimbarIcon.Battery;
			case WidgetTiles.PlainWeather:
				return GlimbarIcon.CloudSun;
			case WidgetTiles.Text:
				return GlimbarIcon.Type;
			case WidgetTiles.Note:
				return GlimbarIcon.Pencil;
			case WidgetTiles.Countdown:
				return GlimbarIcon.Hourglass;
			case WidgetTiles.Calculator:
				return GlimbarIcon.Calculator;
			case WidgetTiles.Currency:
				return GlimbarIcon.Banknote;
			case WidgetTiles.Website:
				return GlimbarIcon.Globe;
			case WidgetTiles.Ping:
				return GlimbarIcon.Activity;
			case WidgetTiles.PlayTime:
				return GlimbarIcon.Gamepad;
			case WidgetTiles.ScreenTime:
				return GlimbarIcon.Monitor;
			case WidgetTiles.Air:
				return GlimbarIcon.Wind;
			case WidgetTiles.Sun:
				return GlimbarIcon.Sunrise;
			case WidgetTiles.Progress:
				return GlimbarIcon.Gauge;
			case WidgetTiles.MusicCover:
			case WidgetTiles.MusicRecord:
				return GlimbarIcon.Music;
			case WidgetTiles.Proxy:
				return GlimbarIcon.Globe;
			default:
				return GlimbarIcon.LayoutGrid;
		}
	}

	private WidgetShelfSettings CreateWidgetShelf(Func<AppSettings> getSettings, Action<Func<AppSettings, AppSettings>> updateSettings, SettingsContext context)
	{
		var shelf = new WidgetShelfSettings
		{
			Owner = this,
			GetSettings = getSettings,
			UpdateSettings = updateSettings,
			Context = context,
			SelectionStatusLabel = CreateTextBlock("", _secondaryTextBrush, 11.5),
			ShelfPanel = new WrapPanel
			{
				Margin = new Thickness(0.0, 0.0, -10.0, 0.0)
			}
		};
		shelf.SelectionStatusLabel.Margin = new Thickness(0.0, 2.0, 0.0, 10.0);
		shelf.ShelfPanel.SizeChanged += shelf.OnShelfSizeChanged;

		_widgetPreviewRefreshAction = shelf.RefreshShelf;
		return shelf;
	}

	private Border CreateWidgetShelfCard(WidgetShelfSettings shelf, WidgetTiles tileKind)
	{
		var (name, description) = GetWidgetInfo(tileKind);
		Image previewImage = new Image
		{
			Stretch = Stretch.Uniform,
			Height = 80.0,
			HorizontalAlignment = HorizontalAlignment.Center
		};
		RenderOptions.SetBitmapScalingMode(previewImage, BitmapScalingMode.HighQuality);
		FrameworkElement fallbackIcon = CreateGlimbarIconMask(GetWidgetIcon(tileKind), 26.0);
		fallbackIcon.Opacity = 0.55;
		fallbackIcon.HorizontalAlignment = HorizontalAlignment.Center;
		fallbackIcon.VerticalAlignment = VerticalAlignment.Center;
		Border preview = new Border
		{
			Height = 86.0,
			CornerRadius = new CornerRadius(12.0),
			Background = new SolidColorBrush(Color.FromArgb(64, 0, 0, 0)),
			Child = new Grid
			{
				Children =
				{
					fallbackIcon,
					previewImage
				}
			},
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0)
		};
		TextBlock orderLabel = new TextBlock
		{
			FontFamily = _bodyFontFamily,
			FontSize = 11.5,
			FontWeight = FontWeights.SemiBold,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		Border orderBadge = new Border
		{
			Width = 22.0,
			Height = 22.0,
			CornerRadius = new CornerRadius(11.0),
			BorderThickness = new Thickness(1.0),
			Child = orderLabel,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(6.0, 0.0, 0.0, 0.0)
		};
		Shape desktopIcon = (Shape)CreateGlimbarIconMask(GlimbarIcon.Monitor, 13.0);
		desktopIcon.HorizontalAlignment = HorizontalAlignment.Center;
		desktopIcon.VerticalAlignment = VerticalAlignment.Center;
		Border desktopToggle = new Border
		{
			Width = 22.0,
			Height = 22.0,
			CornerRadius = new CornerRadius(11.0),
			BorderThickness = new Thickness(1.0),
			Child = desktopIcon,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(6.0, 0.0, 0.0, 0.0),
			Background = Brushes.Transparent,
			Cursor = Cursors.Hand
		};
		desktopToggle.MouseLeftButtonUp += (object obj, MouseButtonEventArgs mouseButtonEvent) =>
		{
			mouseButtonEvent.Handled = true;
			shelf.UpdateSettings(current => current with
			{
				DesktopWidgets = ToggleWidget(current.DesktopWidgets, tileKind, current.ClockStyle, current.DayClockSize)
			});
			shelf.RefreshWidgetSelection(null);
		};
		DockPanel header = new DockPanel
		{
			Margin = new Thickness(2.0, 0.0, 0.0, 2.0),
			LastChildFill = true
		};
		DockPanel.SetDock(orderBadge, Dock.Right);
		DockPanel.SetDock(desktopToggle, Dock.Right);
		header.Children.Add(orderBadge);
		header.Children.Add(desktopToggle);
		header.Children.Add(new TextBlock
		{
			Text = GlimbarLocalization.Translate(name),
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 13.0,
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis
		});
		var details = new StackPanel
		{
			Children =
			{
				header,
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(description),
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 11.5,
					TextWrapping = TextWrapping.Wrap,
					Margin = new Thickness(2.0, 0.0, 0.0, 0.0)
				}
			}
		};
		Border tileBorder = new Border
		{
			Padding = new Thickness(10.0),
			CornerRadius = new CornerRadius(14.0),
			Background = _rowHoverBackgroundBrush,
			BorderThickness = new Thickness(1.5),
			Cursor = Cursors.Hand
		};
		if (tileKind == WidgetTiles.Clock)
		{
			// Keep the only add/remove controls next to the style picker, even on a narrow page.
			details.VerticalAlignment = VerticalAlignment.Center;
			preview.Margin = new Thickness(0, 0, 12, 0);
			tileBorder.Margin = new Thickness(0, 0, 0, 10);
			Grid.SetColumn(details, 1);
			tileBorder.Child = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition { Width = new GridLength(0.48, GridUnitType.Star), MaxWidth = 206 },
					new ColumnDefinition { Width = new GridLength(0.52, GridUnitType.Star) }
				},
				Children = { preview, details }
			};
		}
		else
		{
			details.Children.Insert(0, preview);
			tileBorder.Width = 206;
			tileBorder.Margin = new Thickness(0, 0, 10, 10);
			tileBorder.Child = details;
		}
		RegisterSearchableSettingRow(name, description, tileBorder);
		tileBorder.MouseLeftButtonUp += delegate
		{
			if (shelf.SelectionLimitPopup != null)
			{
				shelf.SelectionLimitPopup.IsOpen = false;
			}
			IReadOnlyList<WidgetTiles> selectedTiles = shelf.GetSettings().GetSelectedWidgets();
			IReadOnlyList<WidgetTiles> updatedTiles = WidgetListNormalizer.Toggle(selectedTiles, tileKind);
			if (updatedTiles == selectedTiles)
			{
				string text = GlimbarLocalization.TranslateFormat("Maximum {0} widgets allowed in the island. Unselect one first to add it.", 4);
				shelf.RefreshWidgetSelection(text);
				shelf.SelectionLimitPopup = ShowTooltipPopup(tileBorder, text);
			}
			else
			{
				shelf.UpdateSettings(current => current with { ChosenWidgets = WidgetListNormalizer.Format(updatedTiles) });
				shelf.RefreshWidgetSelection(null);
			}
		};
		shelf.IslandSelectionControls[tileKind] = (orderBadge, orderLabel, tileBorder);
		shelf.DesktopToggles[tileKind] = (desktopToggle, desktopIcon);

		if (shelf.Context.WidgetPreview is not { } load) return tileBorder;

		// Only a displayed card needs a frame from the island.
		int revision = 0;
		void RefreshPreview()
		{
			int request = ++revision;
			_ = LoadWidgetPreviewAsync(tileKind, previewImage, load,
				() => fallbackIcon.Visibility = Visibility.Collapsed, () => request == revision);
		}
		if (tileKind == WidgetTiles.Clock) shelf.RefreshClockPreview = RefreshPreview;

		previewImage.Loaded += FirstLoad;
		void FirstLoad(object sender, RoutedEventArgs args)
		{
			previewImage.Loaded -= FirstLoad;
			RefreshPreview();
		}
		if (tileKind == WidgetTiles.Photos)
		{
			// Photos can finish decoding after the shelf first appears.
			var retry = new DispatcherTimer(DispatcherPriority.Background, previewImage.Dispatcher)
			{
				Interval = TimeSpan.FromMilliseconds(2500)
			};
			retry.Tick += (_, _) =>
			{
				retry.Stop();
				previewImage.IsVisibleChanged -= ToggleRetry;
				RefreshPreview();
			};
			previewImage.IsVisibleChanged += ToggleRetry;
			void ToggleRetry(object sender, DependencyPropertyChangedEventArgs args) => retry.IsEnabled = previewImage.IsVisible;
		}
		return tileBorder;
	}

	internal async Task LoadWidgetPreviewAsync(WidgetTiles tile, Image image,
		Func<WidgetTiles, Task<TilePicture?>> load, Action onLoaded, Func<bool>? isCurrent = null)
	{
		Dispatcher dispatcher = image.Dispatcher;
		try
		{
			WriteableBitmap bitmap;
			// Release the pooled frame before queueing UI work, even when copying fails.
			using (var picture = await load(tile).ConfigureAwait(false))
			{
				if (picture is null || dispatcher.HasShutdownStarted)
					return;
				bitmap = new WriteableBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32, null);
				bitmap.WritePixels(new Int32Rect(0, 0, picture.Width, picture.Height), picture.Pixels, checked(picture.Width * 4), 0);
				bitmap.Freeze();
			}
			await dispatcher.InvokeAsync(() =>
			{
				if (isCurrent?.Invoke() == false) return;
				image.Source = bitmap;
				onLoaded();
			}).Task.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// The renderer or the image dispatcher shut down. Keep the last preview.
			return;
		}
		catch (Exception error)
		{
			AppLogger.Log($"Widget preview ({tile}): {error.Message}");
		}
	}
}
