namespace Glimbar.Core.Clipboard;

public static class IslandCapturePolicy
{
	public const double SettleSeconds = 1.5;

	public static bool CanIncludeIslandInCapture(bool hideChosen, bool glassReadsScreen)
	{
		if (!hideChosen)
		{
			return !glassReadsScreen;
		}
		return false;
	}

	public static IslandCaptureState UpdateCaptureState(IslandCaptureState state, in IslandCaptureInput input)
	{
		double? recordingSince = input.OwnRecording ? state.RecordingSince ?? input.Now : null;
		bool recordingShown = input.OwnRecording && (state.RecordingShown || (!input.CardShowing && input.AtRest) || input.Now - recordingSince >= 1.5);
		if (!input.OwnShotActive)
		{
			return new IslandCaptureState(false, 0.0, recordingSince, recordingShown);
		}
		if (input.CardShowing)
		{
			return new IslandCaptureState(true, input.Now, recordingSince, recordingShown);
		}
		if (state.Settling && (input.AtRest || input.Now - state.Since >= 1.5))
		{
			return new IslandCaptureState(false, 0.0, recordingSince, recordingShown);
		}
		return state with { RecordingSince = recordingSince, RecordingShown = recordingShown };
	}

	public static bool ShouldExcludeFromCapture(IslandCaptureState state, in IslandCaptureInput input)
	{
		if (CanIncludeIslandInCapture(input.HideChosen, input.GlassReadsScreen) && (!input.OwnShotActive || (!input.CardShowing && !state.Settling)))
		{
			if (input.OwnRecording)
			{
				return !state.RecordingShown;
			}
			return false;
		}
		return true;
	}

	public static bool CanProceedWithCapture(IslandCaptureState state, in IslandCaptureInput input, double captureRequestedAt)
	{
		if (CanIncludeIslandInCapture(input.HideChosen, input.GlassReadsScreen) && (input.CardShowing || state.Settling))
		{
			return input.Now - captureRequestedAt >= 1.5;
		}
		return true;
	}

	public static bool ShouldShowRecordingActivity(bool ownRecording, bool externalRecordingActive, bool canIncludeIsland)
	{
		if (!externalRecordingActive)
		{
			if (ownRecording)
			{
				return !canIncludeIsland;
			}
			return false;
		}
		return true;
	}

	public static bool ShouldShowGlassCaptureWarning(bool hideChosen, bool glassReadsScreen, bool warningAlreadyShown)
	{
		if (glassReadsScreen && !hideChosen)
		{
			return !warningAlreadyShown;
		}
		return false;
	}
}
