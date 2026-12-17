using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class WelcomeTour
	{
		public required AppSettings Settings;

		public required Action<Func<AppSettings, AppSettings>> OnSettingsChanged;

		public Border Header { get; } = new();

		public required SettingsContext Context;

		public required Func<bool> IsTourCompleted;

		public required Action<bool> OnFinished;

		public int CurrentPageIndex;

		public required ContentControl PageHost;

		public required StackPanel[] Pages;

		public required StackPanel PageIndicators;

		public required Button BackButton;

		public required Button NextButton;

		private bool _startupChoiceSubmitted;
		private int _startupRevision;
		private bool _completed;

		public required TextBlock StartupFeedback;

		public required ToggleSwitch StartupToggle;

		public required Window WelcomeWindow;

		public required DispatcherTimer ProgressTimer;

		public required TextBlock ProgressLabel;

		internal void ApplySettings(Func<AppSettings, AppSettings> updateSettings)
		{
			Settings = updateSettings(_pushedSettings ?? Settings);
			_pushedSettings = Settings;
			OnSettingsChanged(updateSettings);
		}

		internal void ChangeLanguage(string language)
		{
			ApplySettings(current => current with { Language = language });
			GlimbarLocalization.SetLanguage(language);
			// Keep the same tour and any pending startup request while replacing the translated controls.
			foreach (var page in Pages) page.Children.Clear();
			WelcomeWindow.Title = GlimbarLocalization.Translate("Welcome to Glimbar");
			WelcomeWindow.FlowDirection = GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			BackButton.Content = GlimbarLocalization.Translate("Back");
			StartupFeedback.Text = GlimbarLocalization.Translate(StartupFailureMessage);
			StartupToggle = new ToggleSwitch(StartupToggle.IsOn) { VerticalAlignment = VerticalAlignment.Center };
			PopulateWelcomePages(this);
			OnTourProgressTick(null, EventArgs.Empty);
		}

		internal bool SetMirrorNotifications(bool mirrorNotifications)
		{
			ApplySettings(current => current with { MirrorNotifications = mirrorNotifications });
			return mirrorNotifications;
		}

		internal bool SetGamerOverlay(bool gamerOverlay)
		{
			ApplySettings(current => current with { GamerOverlay = gamerOverlay });
			return gamerOverlay;
		}

		internal bool SetIslandVolume(bool enabled)
		{
			ApplySettings(current => current.WithIslandVolume(enabled));
			return enabled;
		}

		internal bool SetClipboardEnabled(bool clipboardEnabled)
		{
			ApplySettings(current => current with { ClipboardEnabled = clipboardEnabled });
			return clipboardEnabled;
		}

		internal void ShowPage(int pageIndex)
		{
			CurrentPageIndex = pageIndex;
			PageHost.Content = Pages[pageIndex];
			PageIndicators.Children.Clear();
			for (int dotIndex = 0; dotIndex < Pages.Length; dotIndex++)
			{
				PageIndicators.Children.Add(new Border
				{
					Width = ((dotIndex == pageIndex) ? 18 : 6),
					Height = 6.0,
					CornerRadius = new CornerRadius(3.0),
					Margin = new Thickness(0.0, 0.0, 6.0, 0.0),
					Background = ((dotIndex == pageIndex) ? _accentBrush : _rowBorderBrush)
				});
			}
			BackButton.Visibility = ((pageIndex == 0) ? Visibility.Hidden : Visibility.Visible);
			NextButton.Content = GlimbarLocalization.Translate((pageIndex == Pages.Length - 1) ? "Done" : "Next");
		}

		internal void OnBackClick(object sender, RoutedEventArgs e)
		{
			ShowPage(Math.Max(0, CurrentPageIndex - 1));
		}

		internal void OnNextClick(object sender, RoutedEventArgs e)
		{
			if (CurrentPageIndex == 1 && !_startupChoiceSubmitted)
			{
				_startupChoiceSubmitted = true;
				bool startWithWindows = StartupToggle.IsOn;
				int revision = ++_startupRevision;
				StartupFeedback.Visibility = Visibility.Collapsed;
				QueueStartupChange(Context, startWithWindows, result =>
				{
					if (revision != _startupRevision || (result.Succeeded && result.Enabled == startWithWindows)) return;
					if (result.Enabled is bool actual) StartupToggle.SetChecked(actual, true);
					_startupChoiceSubmitted = result.Enabled.HasValue;
					ShowStartupFailure(StartupFeedback);
				});
			}
			if (CurrentPageIndex == Pages.Length - 1)
			{
				_completed = true;
				WelcomeWindow.Close();
			}
			else
			{
				ShowPage(CurrentPageIndex + 1);
			}
		}

		internal void OnStartupToggled(bool _)
		{
			_startupRevision++;
			_startupChoiceSubmitted = false;
			StartupFeedback.Visibility = Visibility.Collapsed;
		}

		internal void OnTourProgressTick(object? _, EventArgs e)
		{
			if (IsTourCompleted())
			{
				ProgressTimer.Stop();
				ProgressLabel.Text = "✓ " + GlimbarLocalization.Translate("That's it. Move away and it tucks itself back in.");
			}
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(WelcomeWindow);
		}

		internal void OnWelcomeKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				e.Handled = true;
				WelcomeWindow.Close();
			}
		}

		internal void OnWelcomeClosed(object? _, EventArgs e)
		{
			ProgressTimer.Stop();
			_startupRevision++;
			_welcomeTourWindow = null;
			OnFinished(_completed);
		}
	}
}
