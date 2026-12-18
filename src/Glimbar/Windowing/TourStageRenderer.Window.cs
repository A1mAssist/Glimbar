using System;
using System.Windows.Threading;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TourStageRenderer
{
	public void Start()
	{
		if (_started || _disposed)
		{
			return;
		}
		_window.Create(_screen.Left, _screen.Top, _widthPx, _heightPx, GlimbarLocalization.Translate("Glimbar tour"));
		_window.SetClickThrough(false);
		_window.EnableActivation();
		_composition.Initialize(_window.Handle, _widthPx, _heightPx);
		_window.MouseMoved += OnMouseMoved;
		_window.MouseLeft += OnMouseLeft;
		_window.LeftButtonChanged += OnLeftButtonChanged;
		_window.KeyDown += OnKeyDown;
		_window.Destroyed += OnWindowDestroyed;
		_window.ShouldShowHandCursor = ShouldShowHandCursor;
		_window.BringToTop();
		_window.ActivateForInput();
		_started = true;
		_lastTickSeconds = _clock.Elapsed.TotalSeconds;
		ShowStep(0);
		if (!_finished)
		{
			_timer.Start();
		}
	}

	private void OnMouseMoved()
	{
		_hoveredButton = HitTestButton(_window.MousePosition.X / _dpiScale, _window.MousePosition.Y / _dpiScale);
	}

	private void OnMouseLeft()
	{
		_hoveredButton = TourButton.None;
	}

	private void OnLeftButtonChanged(bool down)
	{
		if (_finished || _disposed)
		{
			return;
		}
		float x = _window.MousePosition.X / _dpiScale;
		float y = _window.MousePosition.Y / _dpiScale;
		TourButton hit = HitTestButton(x, y);
		if (down)
		{
			_pressedButton = hit;
			return;
		}
		TourButton pressed = _pressedButton;
		_pressedButton = TourButton.None;
		if (hit == TourButton.None || hit != pressed)
		{
			return;
		}
		if (hit == TourButton.Skip)
		{
			FinishTour();
		}
		else
		{
			AdvanceTour();
		}
	}

	private void OnKeyDown(int virtualKey, bool isRepeat)
	{
		if (_finished || _disposed || isRepeat)
		{
			return;
		}
		if (virtualKey == 0x1B)
		{
			FinishTour();
			return;
		}
		if (virtualKey is 0x0D or 0x20 or 0x27)
		{
			AdvanceTour();
		}
	}

	private void AdvanceTour()
	{
		if (_finished || _disposed)
		{
			return;
		}
		if (_stepIndex + 1 < _steps.Count)
		{
			ShowStep(_stepIndex + 1);
		}
		else
		{
			FinishTour();
		}
	}

	private void FinishTour()
	{
		if (_finished)
		{
			return;
		}
		_finished = true;
		_timer.Stop();
		Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
		Action? finished = Finished;
		dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
		{
			Dispose();
			finished?.Invoke();
		}));
	}

	private void OnWindowDestroyed()
	{
		if (!_disposed && !_finished)
		{
			FinishTour();
		}
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_timer.Stop();
		_timer.Tick -= OnFrameTick;
		_window.MouseMoved -= OnMouseMoved;
		_window.MouseLeft -= OnMouseLeft;
		_window.LeftButtonChanged -= OnLeftButtonChanged;
		_window.KeyDown -= OnKeyDown;
		_window.Destroyed -= OnWindowDestroyed;
		_window.ShouldShowHandCursor = null;
		_composition.Dispose();
		_window.Dispose();
		_taskbar.Dispose();
		_island.Dispose();
		foreach (SKImage image in _ownedImages)
		{
			image.Dispose();
		}
		_ownedImages.Clear();
		foreach (SKFont font in _fonts.Values)
		{
			font.Dispose();
		}
		_fonts.Clear();
		_textPaint.Dispose();
		_fillPaint.Dispose();
		_strokePaint.Dispose();
		Finished = null;
	}
}
