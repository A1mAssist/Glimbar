using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Protocol;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void RefreshPowerPlans()
	{
		var (readOnlyList, guid) = PowerSchemeService.GetPlansAndActiveScheme();
		if (!(guid == _activePowerPlanGuid) || !_powerPlans.SequenceEqual(readOnlyList) || !(_lastPowerRowMode == GetPowerRowMode()))
		{
			_powerPlans = readOnlyList;
			_activePowerPlanGuid = guid;
			RebuildPowerPlanRow();
			if (_controlListKind == ControlListKind.PowerPlans)
			{
				RebuildControlListRows();
			}
			InvalidateIsland();
		}
	}

	private string GetPowerRowMode()
	{
		return _powerRowOverride ?? _settings.PowerRow;
	}

	private void RebuildPowerPlanRow()
	{
		_lastPowerRowMode = GetPowerRowMode();
		if (!PowerPlanSettings.IsPlanSelectable(GetPowerRowMode(), _powerPlans.Count, _activePowerPlanGuid))
		{
			_selectedPowerPlanRow = null;
			return;
		}
		var (namedPlans, hasMorePlans) = PowerPlanSettings.SelectNamedPlans(_powerPlans, _activePowerPlanGuid);
		_selectedPowerPlanRow = new PowerPlanRow(namedPlans, namedPlans.ToList().FindIndex((PowerPlan powerPlan) => powerPlan.Id == _activePowerPlanGuid), hasMorePlans);
	}

	private void SelectPowerPlanRow(int index)
	{
		PowerPlanRow? powerPlanRow = _selectedPowerPlanRow;
		if (powerPlanRow is not null)
		{
			if (index < powerPlanRow.Named.Count)
			{
				ApplyPowerPlan(powerPlanRow.Named[index]);
			}
			else
			{
				OpenControlList(ControlListKind.PowerPlans);
			}
		}
	}

	private void ApplyPowerPlan(PowerPlan plan)
	{
		if (plan.Id == _activePowerPlanGuid)
		{
			return;
		}
		_activePowerPlanGuid = plan.Id;
		_nextPowerPlanRefreshAt = _uptimeStopwatch.Elapsed.TotalSeconds + 1.0;
		if (PowerPlanSettings.NormalizeMode(GetPowerRowMode()) == "auto")
		{
			_powerRowOverride = "plans";
			_pendingSettingsUpdates.Enqueue(current => current with { PowerRow = "plans" });
			WindowServices.Settings.SelectPowerPlanRow("plans");
		}
		RebuildPowerPlanRow();
		if (_controlListKind == ControlListKind.PowerPlans)
		{
			RebuildControlListRows();
		}
		InvalidateIsland();
		Task.Run(() =>
		{
			if (!PowerSchemeService.TrySetActiveScheme(plan.Id))
			{
				PostToMainThread(() =>
				{
					_notifications.Show(GlimbarLocalization.Translate("Power"), GlimbarLocalization.TranslateFormat("Windows would not switch to {0}.", plan.Name), null, 0f, NoticeGlyph.Warning);
					RefreshPowerPlans();
				});
			}
		});
	}
}
