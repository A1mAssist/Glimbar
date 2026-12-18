using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal sealed class SnowSimulation : IDisposable
{
	public const double FrameIntervalSeconds = 1.0 / 30.0;

	private const double VisibilityCheckIntervalSeconds = 0.5;

	private const double MonitorRefreshIntervalSeconds = 2.0;

	private const double DebugLogIntervalSeconds = 10.0;

	private const int MaxRenderFailures = 3;

	private readonly List<SnowRenderer> _renderers = new List<SnowRenderer>();

	private readonly Random _random = new Random();

	private double _lastMonitorRefreshSeconds = double.NegativeInfinity;

	private double _lastFrameSeconds = double.NaN;

	private double _nextFrameSeconds;

	private double _lastDebugLogSeconds;

	private PixelPoint _cursorPosition;

	private bool _hasCursorPosition;

	private Vector2 _cursorVelocity;

	private int _renderFailures;

	public bool IsAnimating { get; private set; }

	[ThreadStatic]
	private static char[]? _windowClassBuffer;

	public double GetNextFrameTimeSeconds()
	{
		return _nextFrameSeconds;
	}

	public void Tick(bool enabled, bool reduceMotion, double nowSeconds, Func<IReadOnlyList<SnowLedge>> getLedges, Func<IReadOnlyList<SnowBar>> getBars)
	{
		if (!enabled || _renderFailures >= 3)
		{
			if (_renderers.Count > 0)
			{
				DisposeRenderers();
				AppLogger.Log(enabled ? "Desktop snow: stopped after repeated drawing failures" : "Desktop snow: stopped");
			}
			IsAnimating = false;
			return;
		}
		if (SnowRenderer.SkipWindowCreationForTesting)
		{
			IsAnimating = true;
			if (nowSeconds >= _nextFrameSeconds)
			{
				_nextFrameSeconds = Math.Max(_nextFrameSeconds + 1.0 / 30.0, nowSeconds + 1.0 / 60.0);
			}
			return;
		}
		if (nowSeconds - _lastMonitorRefreshSeconds >= 2.0)
		{
			RefreshMonitorRenderers(nowSeconds, getBars());
		}
		bool visibilityChecked = false;
		bool needsTopmostRefresh = false;
		bool anyVisible = false;
		foreach (SnowRenderer visibleRenderer in _renderers)
		{
			if (!(nowSeconds - visibleRenderer.LastVisibilityCheckSeconds < 0.5))
			{
				visibleRenderer.RefreshVisibility(nowSeconds);
				visibilityChecked = true;
			}
			needsTopmostRefresh |= visibleRenderer.NeedsTopmostRefresh;
			anyVisible |= !visibleRenderer.IsCovered;
		}
		if (needsTopmostRefresh)
		{
			foreach (SnowRenderer overlay in _renderers)
			{
				overlay.NeedsTopmostRefresh = false;
			}
			IslandWindowHost.RefreshWidgetTopmost();
		}
		IsAnimating = anyVisible && !reduceMotion;
		if (!anyVisible || (reduceMotion && !visibilityChecked))
		{
			_lastFrameSeconds = double.NaN;
		}
		else
		{
			if (!reduceMotion && nowSeconds < _nextFrameSeconds)
			{
				return;
			}
			_nextFrameSeconds = Math.Max(_nextFrameSeconds + 1.0 / 30.0, nowSeconds + 1.0 / 60.0);
			double deltaSeconds = (double.IsNaN(_lastFrameSeconds) ? (1.0 / 30.0) : Math.Clamp(nowSeconds - _lastFrameSeconds, 0.0, 0.1));
			_lastFrameSeconds = nowSeconds;
			UpdateCursorMotion((float)deltaSeconds);
			IReadOnlyList<SnowLedge> ledges = getLedges();
			IReadOnlyList<SnowBar> bars = getBars();
			foreach (SnowRenderer target in _renderers)
			{
				if (target.IsCovered || target.HasRenderFailure)
				{
					continue;
				}
				try
				{
					if (target.UpdateSimulation((float)deltaSeconds, (float)nowSeconds, ledges, bars, _hasCursorPosition ? new PixelPoint?(_cursorPosition) : ((PixelPoint?)null), _cursorVelocity, _random, reduceMotion) && !SnowRenderer.SkipRenderingForTesting)
					{
						target.RenderFrame((float)nowSeconds, reduceMotion);
					}
				}
				catch (Exception exception)
				{
					_renderFailures++;
					target.HasRenderFailure = true;
					_lastMonitorRefreshSeconds = double.NegativeInfinity;
					AppLogger.Log($"Desktop snow: drawing failed ({_renderFailures} of {3}): {exception.Message}");
				}
			}
			if (TaskbarActivator.LoopDebugEnabled && nowSeconds - _lastDebugLogSeconds >= 10.0)
			{
				_lastDebugLogSeconds = nowSeconds;
				AppLogger.Log("Desktop snow: " + string.Join("; ", _renderers.Select((SnowRenderer renderer) => renderer.DescribeFrame())));
			}
		}
	}

	private void UpdateCursorMotion(float deltaSeconds)
	{
		if (!Win32NativeApi.GetCursorPos(out PixelPoint cursor))
		{
			_hasCursorPosition = false;
			return;
		}
		if (_hasCursorPosition && deltaSeconds > 0f)
		{
			Vector2 velocity = new Vector2(cursor.X - _cursorPosition.X, cursor.Y - _cursorPosition.Y) / deltaSeconds;
			_cursorVelocity = Vector2.Lerp(_cursorVelocity, velocity, 0.6f);
		}
		else
		{
			_cursorVelocity = Vector2.Zero;
		}
		_cursorPosition = cursor;
		_hasCursorPosition = true;
	}

	private static NativeRect GetSnowBounds(MonitorInfo monitor, IReadOnlyList<SnowBar> bars)
	{
		NativeRect bounds = monitor.WorkArea;
		foreach (SnowBar bar in bars)
		{
			if (BoundsEqual(bar.Screen, monitor.Bounds))
			{
				if (bar.Edge == IslandSide.Left)
				{
					bounds.Left = monitor.Bounds.Left;
				}
				else if (bar.Edge == IslandSide.Right)
				{
					bounds.Right = monitor.Bounds.Right;
				}
				else
				{
					bounds.Bottom = monitor.Bounds.Bottom;
				}
			}
		}
		return bounds;
	}

	private void RefreshMonitorRenderers(double nowSeconds, IReadOnlyList<SnowBar> bars)
	{
		_lastMonitorRefreshSeconds = nowSeconds;
		List<NativeRect> screenBounds = (from monitor in Win32NativeApi.EnumerateMonitors()
										 select GetSnowBounds(monitor, bars) into bounds
										 where bounds.Right > bounds.Left && bounds.Bottom > bounds.Top
										 select bounds).ToList();
		for (int index = _renderers.Count - 1; index >= 0; index--)
		{
			SnowRenderer renderer = _renderers[index];
			if (renderer.HasRenderFailure || !screenBounds.Any((NativeRect rect) => BoundsEqual(rect, renderer.ScreenBounds)))
			{
				renderer.Dispose();
				_renderers.RemoveAt(index);
			}
		}
		foreach (NativeRect screen in screenBounds)
		{
			if (!_renderers.Any((SnowRenderer existing) => BoundsEqual(existing.ScreenBounds, screen)))
			{
				try
				{
					_renderers.Add(new SnowRenderer(screen, _random));
					AppLogger.Log($"Desktop snow: falling on the screen at ({screen.Left},{screen.Top})-({screen.Right},{screen.Bottom})");
				}
				catch (Exception exception)
				{
					_renderFailures++;
					AppLogger.Log($"Desktop snow: no window for the screen at ({screen.Left},{screen.Top}): {exception.Message}");
				}
			}
		}
	}

	private static bool BoundsEqual(NativeRect first, NativeRect second)
	{
		if (first.Left == second.Left && first.Top == second.Top && first.Right == second.Right)
		{
			return first.Bottom == second.Bottom;
		}
		return false;
	}

	private void DisposeRenderers()
	{
		foreach (SnowRenderer renderer in _renderers)
		{
			renderer.Dispose();
		}
		_renderers.Clear();
		_lastMonitorRefreshSeconds = double.NegativeInfinity;
		_lastFrameSeconds = double.NaN;
	}

	public void Dispose()
	{
		DisposeRenderers();
	}

	internal static bool IsDesktopOrWidgetWindow(nint hwnd)
	{
		if (hwnd == 0)
		{
			return false;
		}
		if (IslandWindowHost.IsOwnedTileWindow(hwnd))
		{
			return true;
		}
		char[] classBuffer = GetWindowClassBuffer();
		int length = Win32NativeApi.GetClassName(hwnd, classBuffer, classBuffer.Length);
		ReadOnlySpan<char> className = classBuffer.AsSpan(0, Math.Max(0, length));
		return className.SequenceEqual("Progman") || className.SequenceEqual("WorkerW");
	}

	private static char[] GetWindowClassBuffer()
	{
		return _windowClassBuffer ?? (_windowClassBuffer = new char[32]);
	}
}
