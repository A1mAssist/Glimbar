using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class TourOverlay
	{
		public bool IsFinished;

		public required Window OverlayWindow;

		public required Action OnFinished;

		public int CurrentStepIndex;

		public required IReadOnlyList<TourStep> Steps;

		public required TextBlock StepTitle;

		public required TextBlock StepBody;

		public required TextBlock StepCounter;

		public required Button NextButton;

		public Rect VirtualScreenBounds;

		public required System.Windows.Shapes.Path DimmingMask;

		public required Ellipse HighlightRing;

		public required Ellipse PulsingHalo;

		public required Grid StepCard;

		internal void FinishTour()
		{
			if (!IsFinished)
			{
				IsFinished = true;
				OverlayWindow.Close();
				OnFinished();
			}
		}

		internal void ShowStep(int stepIndex)
		{
			CurrentStepIndex = stepIndex;
			TourStep step = Steps[stepIndex];
			step.OnShow?.Invoke();
			DispatcherTimer highlightTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds((step.OnShow != null) ? 450 : 0)
			};
			highlightTimer.Tick += delegate
			{
				highlightTimer.Stop();
				if (!IsFinished && CurrentStepIndex == stepIndex) HighlightStep(step);
			};
			highlightTimer.Start();
			StepTitle.Text = GlimbarLocalization.Translate(step.Title);
			StepBody.Text = GlimbarLocalization.Translate(step.Body);
			StepCounter.Text = $"{stepIndex + 1} / {Steps.Count}";
			NextButton.Content = GlimbarLocalization.Translate((stepIndex == Steps.Count - 1) ? "Done" : "Next");
		}

		internal void HighlightStep(TourStep step)
		{
			Matrix matrix = PresentationSource.FromVisual(OverlayWindow)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
			Rect spot = step.Spot();
			System.Windows.Point topLeft = matrix.Transform(new System.Windows.Point(spot.Left, spot.Top));
			System.Windows.Point bottomRight = matrix.Transform(new System.Windows.Point(spot.Right, spot.Bottom));
			Rect highlightBounds = new Rect(topLeft, bottomRight);
			highlightBounds.Offset(0.0 - VirtualScreenBounds.Left, 0.0 - VirtualScreenBounds.Top);
			highlightBounds.Inflate(18.0, 14.0);
			EllipseGeometry geometry = new EllipseGeometry(highlightBounds);
			DimmingMask.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0.0, 0.0, VirtualScreenBounds.Width, VirtualScreenBounds.Height)), geometry);
			Ellipse[] array = new Ellipse[2] { HighlightRing, PulsingHalo };
			foreach (Ellipse obj in array)
			{
				obj.Width = highlightBounds.Width;
				obj.Height = highlightBounds.Height;
				Canvas.SetLeft(obj, highlightBounds.Left);
				Canvas.SetTop(obj, highlightBounds.Top);
			}
			StepCard.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
			double cardLeft = Math.Clamp(highlightBounds.Left + highlightBounds.Width / 2.0 - StepCard.Width / 2.0, 16.0, VirtualScreenBounds.Width - StepCard.Width - 16.0);
			double belowHighlight = highlightBounds.Bottom + 18.0;
			double cardTop = ((belowHighlight + StepCard.DesiredSize.Height < VirtualScreenBounds.Height - 16.0) ? belowHighlight : (highlightBounds.Top - StepCard.DesiredSize.Height - 18.0));
			Canvas.SetLeft(StepCard, cardLeft);
			Canvas.SetTop(StepCard, cardTop);
			DoubleAnimation doubleAnimation = new DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(900L))
			{
				AutoReverse = true,
				RepeatBehavior = new RepeatBehavior(3.0),
				FillBehavior = FillBehavior.Stop
			};
			Timeline.SetDesiredFrameRate(doubleAnimation, 20);
			PulsingHalo.BeginAnimation(UIElement.OpacityProperty, doubleAnimation);
		}

		private void AdvanceTour()
		{
			if (IsFinished) return;
			if (CurrentStepIndex + 1 < Steps.Count)
			{
				ShowStep(CurrentStepIndex + 1);
			}
			else
			{
				FinishTour();
			}
		}

		internal void OnNextClick(object sender, RoutedEventArgs e) => AdvanceTour();

		internal void OnTourKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				FinishTour();
				return;
			}
			if (e.Key is Key.Return or Key.Space or Key.Right) AdvanceTour();
		}

		internal void OnTourLoaded(object sender, RoutedEventArgs e)
		{
			if (Steps.Count == 0) FinishTour();
			else ShowStep(0);
		}

		internal void OnTourClosed(object? _, EventArgs e)
		{
			if (_tourOverlayWindow == OverlayWindow)
			{
				_tourOverlayWindow = null;
			}
			if (!IsFinished)
			{
				IsFinished = true;
				OnFinished();
			}
		}
	}
}
