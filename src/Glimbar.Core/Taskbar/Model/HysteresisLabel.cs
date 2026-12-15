namespace Glimbar.Core.Taskbar.Model;

public sealed class HysteresisLabel
{
	public const double ShowDelaySeconds = 0.4;

	public const double ClearDelaySeconds = 0.3;

	public const double ChangeDelaySeconds = 0.12;

	private const double _epsilon = 1E-06;

	private string? _lastRawLabel;

	private double _rawLabelSince;

	private string? _suppressedLabel;

	private double _lastLabeledValue;

	public string? CurrentLabel { get; private set; }

	public bool IsForced { get; private set; }

	public string? UpdateHover(double nowSeconds, string? hoveredLabel, bool pointerOverPreview)
	{
		if (hoveredLabel != _lastRawLabel)
		{
			_lastRawLabel = hoveredLabel;
			_rawLabelSince = nowSeconds;
		}
		if (hoveredLabel != _suppressedLabel)
		{
			_suppressedLabel = null;
		}
		double hoverDuration = nowSeconds - _rawLabelSince;
		if (CurrentLabel == null)
		{
			if (hoveredLabel != null && hoveredLabel != _suppressedLabel && hoverDuration >= 0.39999900000000005)
			{
				SetLabel(hoveredLabel, nowSeconds, false);
			}
			return CurrentLabel;
		}
		if ((hoveredLabel != null) | pointerOverPreview)
		{
			_lastLabeledValue = nowSeconds;
		}
		if (hoveredLabel != null && hoveredLabel != CurrentLabel && !pointerOverPreview && hoverDuration >= 0.119999)
		{
			SetLabel(hoveredLabel, nowSeconds, false);
		}
		else if (nowSeconds - _lastLabeledValue >= 0.299999)
		{
			ClearLabel();
		}
		return CurrentLabel;
	}

	public string? ClearAndRestartDelay(double nowSeconds)
	{
		ClearLabel();
		_rawLabelSince = nowSeconds;
		return null;
	}

	public void ForceLabel(string label, double nowSeconds)
	{
		SetLabel(label, nowSeconds, true);
	}

	public bool ToggleForcedLabel(string label, double nowSeconds)
	{
		if (CurrentLabel == label && IsForced)
		{
			SuppressLabel(label);
			return false;
		}
		ForceLabel(label, nowSeconds);
		return true;
	}

	public void SuppressLabel(string label)
	{
		ClearLabel();
		_suppressedLabel = label;
	}

	public void Reset()
	{
		ClearLabel();
		_lastRawLabel = null;
		_suppressedLabel = null;
	}

	private void SetLabel(string label, double nowSeconds, bool force)
	{
		CurrentLabel = label;
		IsForced = force;
		_suppressedLabel = null;
		_lastLabeledValue = nowSeconds;
	}

	private void ClearLabel()
	{
		CurrentLabel = null;
		IsForced = false;
	}
}
