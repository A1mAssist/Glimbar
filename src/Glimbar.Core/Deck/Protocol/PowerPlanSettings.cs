using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Deck.Protocol;

public static class PowerPlanSettings
{
	public const string AutoMode = "auto";

	public const string ModesSettingKey = "modes";

	public const string PlansSettingKey = "plans";

	public const int MaxNamedPlans = 4;

	public static readonly Guid BalancedPlanId = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");

	public static string NormalizeMode(string? setting)
	{
		return setting is ModesSettingKey or PlansSettingKey ? setting : AutoMode;
	}

	public static bool IsPlanSelectable(string mode, int planCount, Guid activePlan)
	{
		if (planCount <= 1)
		{
			return false;
		}
		return NormalizeMode(mode) switch
		{
			ModesSettingKey => false,
			PlansSettingKey => true,
			_ => activePlan != Guid.Empty && activePlan != BalancedPlanId
		};
	}

	public static (IReadOnlyList<PowerPlan> Named, bool More) SelectNamedPlans(IReadOnlyList<PowerPlan> plans, Guid activePlan)
	{
		if (plans.Count <= MaxNamedPlans)
		{
			return (Named: plans, More: false);
		}
		List<PowerPlan> namedPlans = plans.Take(MaxNamedPlans - 1).ToList();
		if (namedPlans.All(plan => plan.Id != activePlan))
		{
			PowerPlan[] matchingPlans = plans.Where(plan => plan.Id == activePlan).ToArray();
			if (matchingPlans.Length > 0)
			{
				namedPlans[^1] = matchingPlans[0];
			}
		}
		return (Named: namedPlans, More: true);
	}
}
