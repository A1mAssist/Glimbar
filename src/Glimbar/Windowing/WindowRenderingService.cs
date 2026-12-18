using System;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.UiSupport;

namespace Glimbar.Windowing;

internal sealed class WindowRenderingService
{
	private readonly bool _testSettingsNotDrawn = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SETTINGS_NOT_DRAWN") == "1";
	private readonly bool _testSlowDrawing = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SLOW_DRAWING") == "1";
	private bool _softwareRenderingFallback;
	private int _hoverStreak;

	internal bool SoftwareRenderingFallback => _softwareRenderingFallback;

	internal bool TestSettingsNotDrawn => _testSettingsNotDrawn;

	internal event Action? RecoveryRequested;

	internal static bool IsWpfRenderingError(Exception error)
	{
		for (Exception? exception = error; exception != null; exception = exception.InnerException)
		{
			if (WpfErrorClassifier.IsKnownStallException(exception.HResult, exception.Message))
			{
				return true;
			}
		}
		return false;
	}

	internal void FallbackToSoftwareRendering(string reason)
	{
		if (_softwareRenderingFallback)
		{
			return;
		}
		_softwareRenderingFallback = true;
		AppLogger.Log("Settings: " + reason + "; using software rendering");
		RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		RecoveryRequested?.Invoke();
	}

	internal void ReportSlowHover(string operation, long elapsedMs)
	{
		_hoverStreak = HoverIntentPolicy.AdvanceStreak(_hoverStreak, _testSlowDrawing ? Math.Max(elapsedMs, 5000L) : elapsedMs);
		if (HoverIntentPolicy.HasSustainedIntent(_hoverStreak, _softwareRenderingFallback))
		{
			_softwareRenderingFallback = true;
			AppLogger.Log($"Drawing: {operation} waited {elapsedMs} ms to be drawn, the second in a row; Glimbar's windows are drawn by the processor from now on (the graphics driver keeps them waiting)");
			RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		}
	}
}
