using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed class ChoiceProgressAnimator
{
	private readonly List<ChoiceProgressPreview> _runningPreviews = [];
	private bool _tickerRunning;

	internal void Add(ChoiceProgressPreview preview)
	{
		_runningPreviews.Add(preview);
		if (!_tickerRunning)
		{
			_tickerRunning = true;
			CompositionTarget.Rendering += OnPreviewFrame;
		}
	}

	internal void Remove(ChoiceProgressPreview preview)
	{
		_runningPreviews.Remove(preview);
		if (_runningPreviews.Count == 0 && _tickerRunning)
		{
			_tickerRunning = false;
			CompositionTarget.Rendering -= OnPreviewFrame;
		}
	}

	private void OnPreviewFrame(object? sender, EventArgs e)
	{
		double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
		for (int index = _runningPreviews.Count - 1; index >= 0; index--)
			_runningPreviews[index].Advance(now);
	}
}
