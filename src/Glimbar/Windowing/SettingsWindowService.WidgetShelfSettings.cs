using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using Glimbar.App;
using Glimbar.Core.Widgets;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public sealed class WidgetShelfSettings
	{
		internal required SettingsWindowService Owner;

		public required WrapPanel ShelfPanel;

		public required Func<AppSettings> GetSettings;

		internal Action? RefreshClockPreview;

		public required TextBlock SelectionStatusLabel;

		internal Button? ClearDesktopButton;

		internal Button? ArrangeDesktopButton;

		public Dictionary<WidgetTiles, (Border Button, Shape Icon)> DesktopToggles = [];

		public Dictionary<WidgetTiles, (Border Badge, TextBlock Number, Border Card)> IslandSelectionControls = [];

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		public Popup? SelectionLimitPopup;

		public required SettingsContext Context;

		internal void OnShelfSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (!e.WidthChanged || ShelfPanel.ActualWidth <= 0.0)
			{
				return;
			}
			int columns = Math.Max(1, (int)(ShelfPanel.ActualWidth / 216.0));
			double width = Math.Floor(ShelfPanel.ActualWidth / (double)columns - 10.0);
			foreach (FrameworkElement item in ShelfPanel.Children.OfType<FrameworkElement>())
			{
				item.Width = width;
			}
		}

		internal void RefreshWidgetSelection(string? message = null)
		{
			var settings = GetSettings();
			var selectedTiles = settings.GetSelectedWidgets().ToList();
			SelectionStatusLabel.Text = message ?? GlimbarLocalization.TranslateFormat("{0} of {1} on the island. Click to add or remove; they show in the order you add them.", selectedTiles.Count, 4);
			SelectionStatusLabel.Foreground = ((message == null) ? Owner._secondaryTextBrush : Owner._accentBrush);
			bool atLimit = selectedTiles.Count >= 4;
			HashSet<string> desktopTiles = (from widget in settings.DesktopWidgets
											select global::Glimbar.Core.Widgets.Data.NameTagStripper.StripTag(widget.Tile)).ToHashSet(StringComparer.Ordinal);
			if (ClearDesktopButton is { } clear)
			{
				clear.IsEnabled = desktopTiles.Count > 0;
				clear.ToolTip = clear.IsEnabled ? null : GlimbarLocalization.Translate("There are no widgets on the desktop.");
				AutomationProperties.SetHelpText(clear, clear.ToolTip as string ?? "");
			}
			if (ArrangeDesktopButton is { } arrange)
			{
				arrange.IsEnabled = desktopTiles.Count > 0 && !settings.LockDesktopWidgets;
				arrange.ToolTip = arrange.IsEnabled ? null : GlimbarLocalization.Translate(desktopTiles.Count == 0
					? "There are no widgets on the desktop."
					: "Unlock desktop widgets to arrange them.");
				AutomationProperties.SetHelpText(arrange, arrange.ToolTip as string ?? "");
			}
			foreach (var (tile, (desktopButton, desktopIcon)) in DesktopToggles)
			{
				bool onDesktop = desktopTiles.Contains(tile.ToString());
				desktopButton.Background = (onDesktop ? Owner._accentBrush : System.Windows.Media.Brushes.Transparent);
				desktopButton.BorderBrush = (onDesktop ? Owner._accentBrush : Owner._secondaryTextBrush);
				desktopIcon.Fill = (onDesktop ? Owner._onAccentTextBrush : Owner._primaryTextBrush);
				desktopButton.ToolTip = (onDesktop ? GlimbarLocalization.Translate("On the desktop. Click to take it off.") : GlimbarLocalization.Translate("Add to desktop"));
			}
			foreach (var (tile, (selectionBadge, badgeText, card)) in IslandSelectionControls)
			{
				int selectionIndex = selectedTiles.IndexOf(tile);
				selectionBadge.Opacity = (((selectionIndex < 0) & atLimit) ? 0.35 : 1.0);
				card.ToolTip = (((selectionIndex < 0) & atLimit) ? GlimbarLocalization.Translate("Remove one to add another") : null);
				selectionBadge.Background = ((selectionIndex >= 0) ? Owner._accentBrush : System.Windows.Media.Brushes.Transparent);
				selectionBadge.BorderBrush = ((selectionIndex >= 0) ? Owner._accentBrush : Owner._secondaryTextBrush);
				badgeText.Text = ((selectionIndex >= 0) ? (selectionIndex + 1).ToString() : "+");
				badgeText.Foreground = ((selectionIndex >= 0) ? Owner._onAccentTextBrush : Owner._primaryTextBrush);
				card.BorderBrush = ((selectionIndex >= 0) ? Owner._accentBrush : Owner.ControlBorderBrush);
			}
		}

		internal void RefreshShelf()
		{
			RefreshWidgetSelection(null);
		}
	}
}
