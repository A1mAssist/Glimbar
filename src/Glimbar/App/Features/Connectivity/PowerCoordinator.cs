using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Connectivity;

internal sealed class PowerCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly PowerStatusMonitor _powerStatusMonitor = new();
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _post;
	private readonly NotificationCoordinator _notifications;
	private readonly HudCoordinator _hud;
	private readonly SettingsWindowService _settingsWindow;
	private readonly float _hudSeconds;
	private readonly float _batteryHudSeconds;
	private DisplayCoordinator _display = null!;
	private IReadOnlyList<PowerPlan> _powerPlans = Array.Empty<PowerPlan>();
	private Guid _activePowerPlanGuid;
	private double _nextPowerPlanRefreshAt;
	private PowerPlanRow? _selectedPowerPlanRow;
	private string _lastPowerRowMode = "";
	private string? _powerRowOverride;
	private string _powerModeText = "";
	private (int Seconds, string Language, string Text) _batteryEstimate;
	private bool _wired;
	private bool _disposed;

	internal event Action? Changed;
	internal event Action? Resumed
	{
		add => _powerStatusMonitor.Resumed += value;
		remove => _powerStatusMonitor.Resumed -= value;
	}

	internal PowerCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> post,
		NotificationCoordinator notifications,
		HudCoordinator hud,
		SettingsWindowService settingsWindow,
		float hudSeconds,
		float batteryHudSeconds)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_post = post;
		_notifications = notifications;
		_hud = hud;
		_settingsWindow = settingsWindow;
		_hudSeconds = hudSeconds;
		_batteryHudSeconds = batteryHudSeconds;
	}

	internal void AttachCollaborators(DisplayCoordinator display) => _display = display;

	internal PowerSnapshot Snapshot => _powerStatusMonitor.Snapshot;
	internal bool HasBattery => _powerStatusMonitor.Snapshot.HasBattery;
	internal IReadOnlyList<PowerPlan> Plans => _powerPlans;
	internal Guid ActivePlanId => _activePowerPlanGuid;
	internal PowerPlanRow? SelectedPlanRow => _selectedPowerPlanRow;
	internal string PowerModeText => _powerModeText;
	internal string BatteryDetail => GetBatteryTimeText();

	internal void StartMonitoring()
	{
		if (_wired) return;
		_wired = true;
		_powerStatusMonitor.PowerChanged += OnPowerChanged;
	}

	internal void RefreshStatus() => _powerStatusMonitor.RefreshStatus();

	internal bool RefreshModeText()
	{
		string powerMode = PowerModeService.GetActiveModeName() ?? "";
		if (powerMode == _powerModeText) return false;
		_powerModeText = powerMode;
		return true;
	}

	internal void Tick(double nowSeconds, bool active)
	{
		if (active && nowSeconds >= _nextPowerPlanRefreshAt)
		{
			_nextPowerPlanRefreshAt = nowSeconds + 1.0;
			RefreshPowerPlans();
		}
	}

	internal void RefreshPowerPlans()
	{
		var (plans, activeGuid) = PowerSchemeService.GetPlansAndActiveScheme();
		if (activeGuid == _activePowerPlanGuid && _powerPlans.SequenceEqual(plans) &&
			_lastPowerRowMode == GetPowerRowMode())
			return;

		_powerPlans = plans;
		_activePowerPlanGuid = activeGuid;
		RebuildPowerPlanRow();
		Changed?.Invoke();
		_display.InvalidateIsland();
	}

	internal void ApplyPowerPlan(PowerPlan plan)
	{
		if (plan.Id == _activePowerPlanGuid) return;
		_activePowerPlanGuid = plan.Id;
		_nextPowerPlanRefreshAt = _uptimeStopwatch.Elapsed.TotalSeconds + 1.0;
		if (PowerPlanSettings.NormalizeMode(GetPowerRowMode()) == "auto")
		{
			_powerRowOverride = "plans";
			_settingsStore.QueueEdit(current => current with { PowerRow = "plans" });
			_settingsWindow.SelectPowerPlanRow("plans");
		}
		RebuildPowerPlanRow();
		Changed?.Invoke();
		_display.InvalidateIsland();
		Task.Run(() =>
		{
			if (!PowerSchemeService.TrySetActiveScheme(plan.Id))
			{
				_post(() =>
				{
					_notifications.Show(GlimbarLocalization.Translate("Power"),
						GlimbarLocalization.TranslateFormat("Windows would not switch to {0}.", plan.Name),
						null, 0f, NoticeGlyph.Warning);
					RefreshPowerPlans();
				});
			}
		});
	}

	internal void SelectPowerMode(int index)
	{
		if (index < 0 || index >= PowerModeService.ModeOptions.Length) return;
		string mode = PowerModeService.ModeOptions[index].Name;
		if (!PowerModeService.TrySetMode(mode))
		{
			_notifications.Show(GlimbarLocalization.Translate("Power"), mode == "Best power efficiency"
				? GlimbarLocalization.Translate("Windows only allows that on battery.")
				: GlimbarLocalization.Translate("Windows refused that mode."), null, 0f, NoticeGlyph.None);
		}
		_powerModeText = PowerModeService.GetActiveModeName() ?? "";
		_display.InvalidateIsland();
	}

	internal void ShowPowerModeNotice()
	{
		string? text = PowerModeService.CycleToNextMode();
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Power"), "",
			text ?? GlimbarLocalization.Translate("Power mode unavailable"),
			text == null ? GlimbarLocalization.Translate("This PC has no power mode slider.") : GlimbarLocalization.Translate("Windows power mode"),
			null, NoticeGlyph.Power, null, "", "");
		_notifications.Enqueue(notification, null);
		if (_notifications.EnqueueHudNotice(notification, null))
			_hud.Show(HudKind.Notification, _hudSeconds, "");
	}

	internal void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is not null && settings.PowerRow != previous.PowerRow)
			_powerRowOverride = null;
	}

	internal static string FormatMinutes(int seconds)
	{
		if (seconds < 0) return "";
		int totalMinutes = Math.Max(1, (int)Math.Round(seconds / 60.0));
		if (totalMinutes < 60)
			return GlimbarLocalization.TranslateFormat("{0} min left", totalMinutes);
		int hours = totalMinutes / 60;
		int remainingMinutes = totalMinutes % 60;
		if (remainingMinutes != 0)
			return GlimbarLocalization.TranslateFormat("{0} h {1} min left", hours, remainingMinutes);
		return GlimbarLocalization.TranslateFormat("{0} h left", hours);
	}

	private void OnPowerChanged(PowerEvent powerEvent) =>
		_post(() =>
		{
			if (_settingsStore.Current.ShowBatteryHud)
			{
				switch (powerEvent)
				{
					case PowerEvent.PluggedIn:
						_hud.Show(HudKind.Charging, _batteryHudSeconds, "");
						break;
					case PowerEvent.Unplugged:
						_hud.Show(HudKind.Unplugged, _batteryHudSeconds, "");
						break;
					case PowerEvent.LowBattery:
					case PowerEvent.CriticalBattery:
						_hud.Show(HudKind.LowBattery, _batteryHudSeconds * 2f, "");
						break;
					default:
						_display.InvalidateIsland();
						break;
				}
			}
		});

	private string GetPowerRowMode() => _powerRowOverride ?? _settingsStore.Current.PowerRow;

	private void RebuildPowerPlanRow()
	{
		_lastPowerRowMode = GetPowerRowMode();
		if (!PowerPlanSettings.IsPlanSelectable(GetPowerRowMode(), _powerPlans.Count, _activePowerPlanGuid))
		{
			_selectedPowerPlanRow = null;
			return;
		}
		var (namedPlans, hasMorePlans) = PowerPlanSettings.SelectNamedPlans(_powerPlans, _activePowerPlanGuid);
		_selectedPowerPlanRow = new PowerPlanRow(namedPlans,
			namedPlans.ToList().FindIndex(plan => plan.Id == _activePowerPlanGuid), hasMorePlans);
	}

	private string GetBatteryTimeText()
	{
		if (!_settingsStore.Current.ShowBatteryEstimate) return "";
		int seconds = _powerStatusMonitor.Snapshot.SecondsRemaining;
		string language = GlimbarLocalization.CurrentLanguage.Code;
		if (seconds != _batteryEstimate.Seconds || language != _batteryEstimate.Language)
			_batteryEstimate = (seconds, language, FormatMinutes(seconds));
		return _batteryEstimate.Text;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		if (_wired) _powerStatusMonitor.PowerChanged -= OnPowerChanged;
		_powerStatusMonitor.Dispose();
	}
}
