using System;

namespace Glimbar.Core.Displays;

public static class BrightnessKeyLevel
{
	public const int StepPercent = 10;

	public static int Apply(int currentPercent, bool increase) =>
		Math.Clamp(currentPercent + (increase ? StepPercent : -StepPercent), 0, 100);
}
