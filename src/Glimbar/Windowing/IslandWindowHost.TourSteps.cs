using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowTourOverlay(AppSettings settings, IReadOnlyList<TourStep> steps, Action onFinished)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			_tourOverlayWindow?.Close();
			_tourOverlayWindow = CreateTourOverlay(steps, onFinished);
			_tourOverlayWindow.Show();
			_tourOverlayWindow.Activate();
		}));
	}

	internal static Window CreateTourOverlay(IReadOnlyList<TourStep> steps, Action onFinished)
	{
		var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
		var tourOverlay = new TourOverlay
		{
			OnFinished = onFinished,
			Steps = steps,
			VirtualScreenBounds = screen,
			OverlayWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Glimbar tour"),
				WindowStyle = WindowStyle.None,
				AllowsTransparency = true,
				Background = Brushes.Transparent,
				ShowInTaskbar = false,
				ResizeMode = ResizeMode.NoResize,
				Topmost = true,
				Left = screen.Left,
				Top = screen.Top,
				Width = screen.Width,
				Height = screen.Height
			},
			DimmingMask = new System.Windows.Shapes.Path
			{
				Fill = new SolidColorBrush(Color.FromArgb(184, 0, 0, 0))
			},
			HighlightRing = new Ellipse
			{
				StrokeThickness = 3.0,
				Stroke = _accentBrush,
				IsHitTestVisible = false
			},
			PulsingHalo = new Ellipse
			{
				StrokeThickness = 14.0,
				Stroke = new SolidColorBrush(Color.FromArgb(64, byte.MaxValue, byte.MaxValue, byte.MaxValue)),
				IsHitTestVisible = false
			},
			StepTitle = new TextBlock
			{
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 17.0,
				FontWeight = FontWeights.SemiBold,
				TextWrapping = TextWrapping.Wrap
			},
			StepBody = new TextBlock
			{
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 13.0,
				TextWrapping = TextWrapping.Wrap,
				Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
			},
			StepCounter = new TextBlock
			{
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 11.0,
				VerticalAlignment = VerticalAlignment.Center
			},
			NextButton = CreateTextButton("Next"),
			StepCard = new Grid
			{
				Width = 340.0 * _uiScale
			}
		};
		Canvas canvas = new Canvas();
		canvas.Children.Add(tourOverlay.DimmingMask);
		canvas.Children.Add(tourOverlay.PulsingHalo);
		canvas.Children.Add(tourOverlay.HighlightRing);
		tourOverlay.NextButton.Background = _accentBrush;
		tourOverlay.NextButton.Foreground = _onAccentTextBrush;
		tourOverlay.NextButton.FontWeight = FontWeights.SemiBold;
		tourOverlay.NextButton.Padding = new Thickness(18.0, 6.0, 18.0, 6.0);
		tourOverlay.NextButton.Template = CreateTourButtonTemplate();
		Button skipButton = CreateTextButton("Skip tour", tourOverlay.FinishTour);
		skipButton.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 0.0),
			LastChildFill = false
		};
		DockPanel.SetDock(tourOverlay.StepCounter, Dock.Left);
		DockPanel.SetDock(tourOverlay.NextButton, Dock.Right);
		DockPanel.SetDock(skipButton, Dock.Right);
		dockPanel.Children.Add(tourOverlay.StepCounter);
		dockPanel.Children.Add(tourOverlay.NextButton);
		dockPanel.Children.Add(skipButton);
		Border border = new Border
		{
			Background = _windowSurfaceBrush,
			CornerRadius = new CornerRadius(16.0),
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			Padding = new Thickness(18.0),
			Child = new StackPanel
			{
				Children =
				{
					tourOverlay.StepTitle,
					tourOverlay.StepBody,
					dockPanel
				}
			}
		};
		RenderOptions.SetClearTypeHint(border, ClearTypeHint.Enabled);
		TextOptions.SetTextFormattingMode(border, TextFormattingMode.Ideal);
		tourOverlay.StepCard.Children.Add(new Border
		{
			Background = _windowSurfaceBrush,
			CornerRadius = new CornerRadius(16.0),
			Effect = new DropShadowEffect
			{
				BlurRadius = 24.0,
				ShadowDepth = 3.0,
				Opacity = 0.4,
				Color = Colors.Black
			}
		});
		tourOverlay.StepCard.Children.Add(border);
		if (_uiScale > 1.001)
		{
			border.LayoutTransform = new ScaleTransform(_uiScale, _uiScale);
		}
		canvas.Children.Add(tourOverlay.StepCard);
		tourOverlay.OverlayWindow.Content = canvas;
		tourOverlay.CurrentStepIndex = -1;
		tourOverlay.NextButton.Click += tourOverlay.OnNextClick;
		tourOverlay.OverlayWindow.KeyDown += tourOverlay.OnTourKeyDown;
		tourOverlay.OverlayWindow.Loaded += tourOverlay.OnTourLoaded;
		tourOverlay.OverlayWindow.Closed += tourOverlay.OnTourClosed;
		return tourOverlay.OverlayWindow;
	}
}
