using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const string StartupFailureMessage = "Couldn't change the startup setting. Try again.";

	private static void QueueStartupChange(SettingsContext context, bool enabled, Action<StartupChangeResult> completed)
	{
		var dispatcher = Dispatcher.CurrentDispatcher;
		_settingsTaskQueue = _settingsTaskQueue.ContinueWith(_ =>
		{
			StartupChangeResult result;
			try { result = context.SetStartup(enabled); }
			catch (Exception exception)
			{
				AppLogger.Log("Run at startup: " + exception.Message);
				result = new(false, StartupRegistration.TryReadEnabledState(context.IsStartupEnabled));
			}
			// Post before the next write starts so the last confirmed state follows Windows' write order.
			dispatcher.BeginInvoke(() => completed(result));
		}, TaskScheduler.Default);
	}

	private static TextBlock CreateStartupFeedback()
	{
		var status = CreateTextBlock(StartupFailureMessage, _accentTextBrush, 12, FontWeights.SemiBold);
		status.Margin = new Thickness(0, 3, 0, 0);
		status.Visibility = Visibility.Collapsed;
		AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
		return status;
	}

	private static void ShowStartupFailure(TextBlock status)
	{
		status.Visibility = Visibility.Visible;
		if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
			UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
	}

	private static Grid BuildStartupToggleRow(SettingsContext context)
	{
		bool confirmed = context.IsStartupEnabled();
		var toggle = new ToggleSwitch(confirmed) { VerticalAlignment = VerticalAlignment.Center };
		var status = CreateStartupFeedback();
		int latestRequest = 0;
		toggle.Toggled += enabled =>
		{
			int request = ++latestRequest;
			status.Visibility = Visibility.Collapsed;
			AutomationProperties.SetItemStatus(toggle, GlimbarLocalization.Translate("Waiting for Windows…"));
			QueueStartupChange(context, enabled, result =>
			{
				confirmed = result.Enabled ?? confirmed;
				if (request != latestRequest) return;
				toggle.SetChecked(confirmed, true);
				bool applied = result.Succeeded && result.Enabled == enabled;
				AutomationProperties.SetItemStatus(toggle, applied ? "" : status.Text);
				if (!applied) ShowStartupFailure(status);
			});
		};
		return BuildSettingRow(Labels.RunAtStartup, toggle, feedback: status);
	}

	private static Grid BuildFpsPermissionRow(SettingsContext context)
	{
		if (context.HasFpsPermission())
		{
			return BuildSettingRow(Labels.FpsAllowed, CreateStatusDotRow("Allowed", true), true);
		}
		if (context.IsFpsGroupMember())
		{
			return BuildSettingRow(Labels.FpsPending, CreateStatusDotRow("Sign out to finish", false), true);
		}
		TextBlock status = CreateTextBlock("", _secondaryTextBrush, 11.5);
		Button allow = CreateTextButton("Allow…");
		allow.Click += (_, _) =>
		{
			allow.IsEnabled = false;
			status.Text = GlimbarLocalization.Translate("Waiting for Windows…");
			RunOnDispatcherAsync(status.Dispatcher, context.GrantFpsPermission, (bool granted) =>
			{
				status.Text = (granted ? GlimbarLocalization.Translate("Added. Sign out and back in, then the overlay shows FPS.") : GlimbarLocalization.Translate("Not added (the prompt was declined or failed)."));
				allow.IsEnabled = !granted;
			}, "FPS permission", () =>
			{
				status.Text = GlimbarLocalization.Translate("Not added (the prompt was declined or failed).");
				allow.IsEnabled = true;
			});
		};
		StackPanel stackPanel = new StackPanel();
		stackPanel.Children.Add(allow);
		stackPanel.Children.Add(status);
		return BuildSettingRow(Labels.FpsPermission, stackPanel, true);
	}

	private static Grid BuildHardwareAccelerationRow(AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		bool defaultsToProcessor = D3D12CompositionRenderer.AffectedAdapterName != null;
		bool enabled = Glimbar.Core.UiSupport.GraphicsAdapterPolicy.ShouldUseSoftware(settings.ProcessorDrawing, settings.CardDrawing, defaultsToProcessor);
		return BuildToggleRow(Labels.ProcessorDrawing(defaultsToProcessor), enabled, useProcessor =>
		{
			updateSettings(current => current with
			{
				ProcessorDrawing = useProcessor,
				CardDrawing = !useProcessor && defaultsToProcessor
			});
			return useProcessor;
		});
	}

	private static UIElement BuildBrowserExtensionsEditor(Func<IReadOnlyList<BrowserExtension>> readExtensions, Action<IReadOnlyList<BrowserExtension>> saveExtensions)
	{
		var extensions = new ExtensionSettingsSection
		{
			GetExtensions = readExtensions,
			SaveExtensions = saveExtensions,
			ExtensionRowsPanel = new StackPanel(),
			StatusLabel = CreateTextBlock("", _secondaryTextBrush, 11.5)
		};
		extensions.StatusLabel.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		extensions.RebuildExtensionRows();
		return extensions.ExtensionRowsPanel;
	}

	private static Grid BuildObsStatusRow()
	{
		var status = new ContentControl
		{
			Focusable = false,
			IsTabStop = false,
			VerticalAlignment = VerticalAlignment.Center
		};
		var row = BuildSettingRow(Labels.ObsStatus, status);
		row.IsVisibleChanged += CheckObsOnce;
		row.IsEnabledChanged += CheckObsOnce;
		return row;

		void CheckObsOnce(object sender, DependencyPropertyChangedEventArgs args)
		{
			if (!row.IsVisible || !row.IsEnabled) return;
			row.IsVisibleChanged -= CheckObsOnce;
			row.IsEnabledChanged -= CheckObsOnce;
			var description = row.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().Last();
			description.Text = GlimbarLocalization.Translate("Looking for OBS on this PC…");
			RunOnDispatcherAsync(row.Dispatcher, ObsConfig.LoadObsConfig, config =>
			{
				bool available = config.Installed && config.ServerEnabled;
				description.Text = GlimbarLocalization.Translate(config.GetSetupMessage());
				status.Content = CreateStatusDotRow(available ? "Found" : "Not found", available);
			}, "OBS status", () =>
			{
				description.Text = GlimbarLocalization.Translate(Labels.ObsStatus.Description);
				status.Content = CreateStatusDotRow("Not found", false);
			});
		}
	}

	private static (string Key, string Label)[] BuildMonitorOptions(string selected)
	{
		List<(string, string)> list = new List<(string, string)>
		{
			("", "Main display"),
			("*every", GlimbarLocalization.Translate("Every screen"))
		};
		foreach (MonitorInfo item in Win32NativeApi.EnumerateMonitors())
		{
			MonitorInfo monitor = item;
			string text = Win32NativeApi.GetMonitorDeviceName(in monitor);
			if (text.Length > 0)
			{
				list.Add((text, $"{NormalizeMonitorLabel(text)} · {monitor.Bounds.Width} × {monitor.Bounds.Height}"));
			}
		}
		if (selected.Length > 0 && !list.Any(((string Key, string Label) tuple) => tuple.Key == selected))
		{
			list.Add((selected, GlimbarLocalization.TranslateFormat("{0} (not connected)", NormalizeMonitorLabel(selected))));
		}
		return list.ToArray();
	}

	private static string NormalizeMonitorLabel(string label)
	{
		int prefixLength = MemoryExtensions.TrimEnd(label, "0123456789").Length;
		string screen = prefixLength == label.Length ? label : label[prefixLength..];
		return GlimbarLocalization.TranslateFormat("Screen {0}", screen);
	}
}
