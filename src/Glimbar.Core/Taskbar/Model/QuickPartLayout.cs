using System;

namespace Glimbar.Core.Taskbar.Model;

public static class QuickPartLayout
{
	public const int Windows11MinBuild = 22000;

	public static readonly TimeSpan ForegroundCheckDelay = TimeSpan.FromSeconds(2L);

	private const int _stepCount = 50;

	private const float _stepTolerance = 0.001f;

	public static bool UsesLegacyFlyouts(int windowsBuild)
	{
		return windowsBuild < Windows11MinBuild;
	}

	public static bool IsFlyoutHostProcess(string processName)
	{
		if (!processName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) && !processName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase))
		{
			return processName.Equals("SndVol", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public static string GetSettingsUri(QuickPart part)
	{
		return part switch
		{
			QuickPart.Network => "ms-availablenetworks:",
			QuickPart.Volume => "ms-settings:sound",
			_ => "ms-settings:batterysaver",
		};
	}

	public static string GetContextMenuUri(QuickPart part)
	{
		return part switch
		{
			QuickPart.Network => "ms-settings:network-status",
			QuickPart.Volume => "ms-settings:apps-volume",
			_ => "ms-settings:powersleep",
		};
	}

	public static float ApplyVolumeSteps(float volume, int steps)
	{
		if (steps == 0)
		{
			return volume;
		}
		float stepPosition = volume * _stepCount;
		float nearestStep = MathF.Round(stepPosition);
		if (MathF.Abs(stepPosition - nearestStep) < 0.05f)
		{
			stepPosition = nearestStep;
		}
		return Math.Clamp(((steps > 0) ? MathF.Floor(stepPosition) : MathF.Ceiling(stepPosition)) + (float)steps, 0f, _stepCount) / _stepCount;
	}
}
