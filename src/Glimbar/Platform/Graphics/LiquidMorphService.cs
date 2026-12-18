using System;
using System.Threading.Tasks;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal sealed class LiquidMorphService : IDisposable
{
	private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(20L);

	private static readonly TimeSpan FrameInterval = TimeSpan.FromSeconds(2L);

	private readonly object _gate = new();

	private LiquidMorphRenderer? _renderer;

	private NativeRect _islandBounds;

	private nint _islandWindowHandle;

	private volatile bool _animationsEnabled = true;

	private volatile bool _suppressedByFullscreen;

	private int _idleGeneration;

	private bool _disposed;

	public bool AnimationsEnabled
	{
		get => _animationsEnabled;
		set => _animationsEnabled = value;
	}

	public bool SuppressedByFullscreen
	{
		get => _suppressedByFullscreen;
		set => _suppressedByFullscreen = value;
	}

	public SKColor FillColor { get; set; } = new SKColor(11, 11, 12);

	internal NativeRect IslandBounds
	{
		get
		{
			lock (_gate)
			{
				return _islandBounds;
			}
		}
	}

	internal nint IslandWindowHandle
	{
		get
		{
			lock (_gate)
			{
				return _islandWindowHandle;
			}
		}
	}

	public void SetIslandBounds(NativeRect islandBounds)
	{
		lock (_gate)
		{
			_islandBounds = islandBounds;
		}
	}

	public void SetIslandWindowHandle(nint hwnd)
	{
		lock (_gate)
		{
			_islandWindowHandle = hwnd;
		}
	}

	public void AnimateExpansion(NativeRect panelBounds, float cornerRadius, Action completed)
	{
		UiDispatcher.Post(() =>
		{
			if (_disposed)
			{
				completed();
				return;
			}
			NativeRect bounds = IslandBounds;
			if (!AnimationsEnabled || SuppressedByFullscreen || IsTooSmallToRender(bounds) || IsTooSmallToRender(panelBounds))
			{
				completed();
			}
			else
			{
				try
				{
					(_renderer ??= new LiquidMorphRenderer(this)).StartMorph(bounds, panelBounds, cornerRadius, true, completed);
				}
				catch (Exception exception)
				{
					HandleRenderFailure(exception);
					completed();
				}
				_ = ReleaseWhenIdleAsync(IdleTimeout);
			}
		});
	}

	public void CancelExpansion(Action completed)
	{
		UiDispatcher.Post(() =>
		{
			_renderer?.CancelExpansion(completed);
		});
	}

	public void AnimateCollapse(NativeRect panelBounds, float cornerRadius)
	{
		UiDispatcher.Post(() =>
		{
			if (_disposed)
				return;
			NativeRect bounds = IslandBounds;
			if (AnimationsEnabled && !SuppressedByFullscreen && !IsTooSmallToRender(bounds) && !IsTooSmallToRender(panelBounds))
			{
				try
				{
					(_renderer ??= new LiquidMorphRenderer(this)).StartMorph(bounds, panelBounds, cornerRadius, false, null);
				}
				catch (Exception exception)
				{
					HandleRenderFailure(exception);
				}
				_ = ReleaseWhenIdleAsync(FrameInterval);
			}
		});
	}

	public void Dispose()
	{
		_disposed = true;
		_idleGeneration++;
		_renderer?.Dispose();
		_renderer = null;
	}

	internal void HandleRenderFailure(Exception exception)
	{
		PlatformLog.Log("Liquid morph: " + exception.Message);
		_renderer?.Dispose();
		_renderer = null;
	}

	internal static bool IsTooSmallToRender(NativeRect rect)
	{
		if (rect.Right - rect.Left >= 4)
			return rect.Bottom - rect.Top < 4;
		return true;
	}

	private async Task ReleaseWhenIdleAsync(TimeSpan interval)
	{
		int generation = ++_idleGeneration;
		await Task.Delay(interval);
		while (generation == _idleGeneration && _renderer != null)
		{
			if (!_renderer.Running)
			{
				_renderer.Dispose();
				_renderer = null;
				return;
			}
			await Task.Delay(FrameInterval);
		}
	}
}
