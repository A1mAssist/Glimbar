using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class SettingsWindowState(SettingsWindowService owner, Window window, Stopwatch elapsed, bool reused)
	{
		private readonly long _builtAt = elapsed.ElapsedMilliseconds;

		internal void LogFirstLayout(object? sender, EventArgs args)
		{
			window.LayoutUpdated -= LogFirstLayout;
			AppLogger.Log($"Settings: built in {_builtAt} ms, on screen after {elapsed.ElapsedMilliseconds} ms (window reused: {reused})");
		}

		internal void WaitForReplacement(Window previous)
		{
			var timeout = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
			timeout.Tick += Finish;
			window.ContentRendered += OnRendered;
			window.Closed += Finish;
			window.IsVisibleChanged += OnVisibilityChanged;
			timeout.Start();

			void OnRendered(object? sender, EventArgs args) =>
				window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => Finish(sender, args));

			void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
			{
				// A close before the first frame must retire the old topmost window, too.
				if (args.NewValue is false)
					Finish(sender, EventArgs.Empty);
			}

			void Finish(object? sender, EventArgs args)
			{
				if (!timeout.IsEnabled)
					return;
				timeout.Stop();
				timeout.Tick -= Finish;
				window.ContentRendered -= OnRendered;
				window.Closed -= Finish;
				window.IsVisibleChanged -= OnVisibilityChanged;
				try
				{
					if (owner._settingsWindow == window && window.IsVisible)
					{
						owner.ActivateWindow(window);
						owner.TrackFirstDraw();
					}
				}
				catch (InvalidOperationException error)
				{
					AppLogger.Log("Settings swap: " + error.Message);
				}
				finally
				{
					try
					{
						if (owner._settingsWindow != previous)
							owner.CloseSettingsWindowShell(previous);
					}
					catch (InvalidOperationException error)
					{
						AppLogger.Log("Settings swap close: " + error.Message);
					}
				}
			}
		}
	}
}
