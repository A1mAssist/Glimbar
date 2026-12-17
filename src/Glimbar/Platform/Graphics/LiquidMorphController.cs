using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal static class LiquidMorphController
{
	public sealed class LiquidMorphRenderer : IDisposable
	{
		private const double ExpansionDurationSeconds = 0.52;

		private const double CollapseDurationSeconds = 0.4;

		private const double FadeDelaySeconds = 0.08;

		private const double FadeDurationSeconds = 0.14;

		private const uint FenceTimeoutMs = 250u;

		private const int MorphPaddingPixels = 24;

		private const float MaxIslandInsetPixels = 12f;

		private GlimbarDrawerWindow? _window;

		private D3D12CompositionRenderer? _renderer;

		private readonly Stopwatch _clock = new Stopwatch();

		private NativeRect _targetRect;

		private NativeRect _fromRect;

		private NativeRect _toRect;

		private float _targetCornerRadius;

		private bool _expanding;

		private bool _running;

		private Action? _completed;

		private Action? _transitionOwner;

		private double _startSeconds = -1.0;

		private const int MinimumFrameIntervalMs = 6;

		private int _generation;

		private bool _excluded;

		private bool _renderUnderIsland;

		private SKRuntimeEffect? _shaderEffect;

		public bool Running => _running;

		public void StartMorph(NativeRect fromRect, NativeRect toRect, float targetCornerRadius, bool expanding, Action? completed)
		{
			Action? previousCompletion = _completed;
			_completed = null;
			previousCompletion?.Invoke();
			_fromRect = fromRect;
			_toRect = toRect;
			_targetCornerRadius = targetCornerRadius;
			_expanding = expanding;
			_completed = completed;
			_transitionOwner = completed;
			_startSeconds = -1.0;
			_targetRect = UnionRectWithPadding(fromRect, toRect, 24);
			EnsureResources();
			bool shouldExclude = FillColor.Alpha < byte.MaxValue && !WindowCaptureRegion.FreezeGlass;
			if (shouldExclude != _excluded)
			{
				_excluded = shouldExclude;
				CaptureExclusionState.SetWindowExclusion(_window.Handle, shouldExclude);
			}
			else
			{
				CaptureExclusionState.ApplyWindowDisplayAffinity(_window.Handle);
			}
			_window.SetBounds(_targetRect.Left, _targetRect.Top, _targetRect.Right - _targetRect.Left, _targetRect.Bottom - _targetRect.Top);
			_renderer.Resize(_targetRect.Right - _targetRect.Left, _targetRect.Bottom - _targetRect.Top);
			_clock.Restart();
			nint islandHwnd = LiquidMorphController.GetIslandWindowHandle();
			_renderUnderIsland = islandHwnd != 0;
			long started = Stopwatch.GetTimestamp();
			RenderFrame();
			_window.SetVisible(true, false);
			if (_renderUnderIsland && !Win32NativeApi.SetWindowPos(_window.Handle, islandHwnd, 0, 0, 0, 0, 531u))
			{
				_renderUnderIsland = false;
				RenderFrame();
			}
			_rendering = true;
			_ = RunFramesAsync(started);
		}

		[MemberNotNull(nameof(_window), nameof(_renderer))]
		private void EnsureResources()
		{
			if (_window is not null && _renderer is not null) return;
			var window = new GlimbarDrawerWindow();
			D3D12CompositionRenderer? renderer = null;
			try
			{
				window.SetNoActivate(true);
				window.Create(0, 0, 64, 64);
				window.SetClickThrough(true);
				renderer = new D3D12CompositionRenderer { FenceTimeoutMs = FenceTimeoutMs };
				renderer.Initialize(window.Handle, 64, 64);
				_window = window;
				_renderer = renderer;
			}
			catch
			{
				renderer?.Dispose();
				window.Dispose();
				throw;
			}
		}

		private async Task RunFramesAsync(long started)
		{
			_running = true;
			int generation = ++_generation;
			while (_running && generation == _generation)
			{
				// Always yield. The delay posts back to the UI dispatcher even for a hidden HWND.
				double delay = MinimumFrameIntervalMs - Stopwatch.GetElapsedTime(started).TotalMilliseconds;
				await Task.Delay(Math.Max(1, (int)Math.Ceiling(delay)));
				if (!_running || generation != _generation) return;
				started = Stopwatch.GetTimestamp();
				try
				{
					RenderFrame();
				}
				catch (Exception exception)
				{
					AppLogger.Log("Liquid morph frame: " + exception.Message);
					Complete();
					LiquidMorphController.HandleRenderFailure(exception);
					return;
				}
			}
		}

		private void RenderFrame()
		{
			double totalSeconds = _clock.Elapsed.TotalSeconds;
			double durationSeconds = (_expanding ? 0.52 : 0.4);
			float progress = (float)Math.Clamp(totalSeconds / durationSeconds, 0.0, 1.0);
			float fade = 1f;
			if (progress >= 1f)
			{
				if (!_expanding)
				{
					Complete();
					return;
				}
				if (_startSeconds < 0.0)
				{
					_startSeconds = totalSeconds;
					Action? onExpanded = _completed;
					_completed = null;
					onExpanded?.Invoke();
				}
				fade = 1f - (float)Math.Clamp((totalSeconds - _startSeconds - 0.08) / 0.14, 0.0, 1.0);
				if (fade <= 0f)
				{
					Complete();
					return;
				}
			}
			_renderer?.RenderFrame((SKCanvas canvas) =>
			{
				Draw(canvas, progress, fade);
			}, null);
		}

		private void Complete()
		{
			_running = false;
			_generation++;
			Action? onCompleted = _completed;
			_completed = null;
			try
			{
				onCompleted?.Invoke();
			}
			finally
			{
				try
				{
					if (!_running) _window?.SetVisible(false);
				}
				catch (Exception exception)
				{
					AppLogger.Log("Liquid morph hide: " + exception.Message);
				}
				_rendering = _running;
			}
		}

		public void CancelExpansion(Action completed)
		{
			if (_running && _expanding && ReferenceEquals(_transitionOwner, completed))
			{
				_completed = null;
				Complete();
			}
		}

		private void Draw(SKCanvas canvas, float progress, float scale)
		{
			SKPoint origin = new SKPoint(_targetRect.Left, _targetRect.Top);
			NativeRect bounds = LiquidMorphController.IslandBounds;
			SKRect islandRect = ToSkRect(LiquidMorphController.IsTooSmallToRender(bounds) ? _fromRect : bounds, origin);
			SKRect panelRect = ToSkRect(_toRect, origin);
			float positionProgress;
			float sizeProgress;
			if (_expanding)
			{
				positionProgress = EaseOvershoot(progress);
				sizeProgress = EaseOvershoot(Math.Clamp((progress - 0.08f) / 0.92f, 0f, 1f));
			}
			else
			{
				positionProgress = 1f - progress * progress * (3f - 2f * progress);
				sizeProgress = Math.Clamp(positionProgress * 1.1f, 0f, 1f);
			}
			float baseHeight = MathF.Min(islandRect.Height, 44f);
			SKSize initialHalfSize = new SKSize(MathF.Min(MathF.Min(islandRect.Width, panelRect.Width) * 0.32f, baseHeight * 1.6f), baseHeight * 0.38f);
			SKPoint startCenter = new SKPoint(islandRect.MidX, islandRect.Bottom - initialHalfSize.Height * 0.6f);
			float initialRadius = MathF.Min(initialHalfSize.Width, initialHalfSize.Height);
			SKPoint dropCenter = new SKPoint(Lerp(startCenter.X, panelRect.MidX, positionProgress), Lerp(startCenter.Y, panelRect.MidY, positionProgress));
			SKSize dropHalfSize = new SKSize(Lerp(initialHalfSize.Width, panelRect.Width / 2f, sizeProgress), Lerp(initialHalfSize.Height, panelRect.Height / 2f, sizeProgress));
			float stretch = 1f + 0.16f * MathF.Sin(MathF.PI * Math.Clamp(_expanding ? (progress * 1.3f) : (1f - progress), 0f, 1f));
			dropHalfSize = new SKSize(dropHalfSize.Width / MathF.Sqrt(stretch), dropHalfSize.Height * stretch);
			float dropRadius = Lerp(initialRadius, _targetCornerRadius, sizeProgress);
			dropRadius = MathF.Min(dropRadius, MathF.Min(dropHalfSize.Width, dropHalfSize.Height));
			float maxBlendDistance = Math.Clamp(islandRect.Height * 1.6f, 36f, 96f);
			float blendFactor = (_expanding ? (1f - SmoothStep(0.3f, 0.72f, progress)) : SmoothStep(0.25f, 0.7f, progress));
			float blendDistance = maxBlendDistance * blendFactor;
			SKRect shaderIslandRect = islandRect;
			float islandRadius = GetCornerRadius(islandRect);
			if (_renderUnderIsland)
			{
				float inset = MathF.Min(12f, islandRect.Height / 4f);
				shaderIslandRect = SKRect.Inflate(islandRect, 0f - inset, 0f - inset);
				islandRadius = MathF.Max(0f, islandRadius - inset);
			}
			using SKShader? shader = CreateLiquidShader(shaderIslandRect, islandRadius, dropCenter, dropHalfSize, dropRadius, blendDistance, scale, _renderUnderIsland);
			if (shader == null)
			{
				return;
			}
			using SKPaint paint = new SKPaint
			{
				Shader = shader,
				IsAntialias = true
			};
			canvas.DrawRect(SKRect.Create(0f, 0f, _targetRect.Right - _targetRect.Left, _targetRect.Bottom - _targetRect.Top), paint);
		}

		private static float GetCornerRadius(SKRect rect)
		{
			return MathF.Min(rect.Height / 2f, MathF.Max(18f, rect.Height * 0.2f));
		}

		private static SKRect ToSkRect(NativeRect rect, SKPoint origin)
		{
			return new SKRect((float)rect.Left - origin.X, (float)rect.Top - origin.Y, (float)rect.Right - origin.X, (float)rect.Bottom - origin.Y);
		}

		private static NativeRect UnionRectWithPadding(NativeRect rectA, NativeRect rectB, int padding)
		{
			return new NativeRect
			{
				Left = Math.Min(rectA.Left, rectB.Left) - padding,
				Top = Math.Min(rectA.Top, rectB.Top) - padding,
				Right = Math.Max(rectA.Right, rectB.Right) + padding,
				Bottom = Math.Max(rectA.Bottom, rectB.Bottom) + padding
			};
		}

		private static float EaseOvershoot(float progress)
		{
			if (!(progress >= 1f))
			{
				return 1f - MathF.Exp(-6.2f * progress) * MathF.Cos(5.2f * progress);
			}
			return 1f;
		}

		private static float SmoothStep(float edge0, float edge1, float value)
		{
			float fraction = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
			return fraction * fraction * (3f - 2f * fraction);
		}

		private static float Lerp(float from, float target, float fraction)
		{
			return from + (target - from) * fraction;
		}

		private SKShader? CreateLiquidShader(SKRect bounds, float radius, SKPoint origin, SKSize size, float progress, float from, float targetValue, bool expanding)
		{
			if (_shaderEffect == null)
			{
				_shaderEffect = SKRuntimeEffect.CreateShader(ShaderSources.LiquidMorph, out var errors) ?? throw new InvalidOperationException("Liquid morph shader: " + errors);
			}
			SKColor fillColor = FillColor;
			SKRuntimeShaderBuilder builder = new SKRuntimeShaderBuilder(_shaderEffect);
			using (builder.Uniforms)
			{
				builder.Uniforms["islandBox"] = new float[4]
				{
					bounds.MidX,
					bounds.MidY,
					bounds.Width / 2f,
					bounds.Height / 2f
				};
				builder.Uniforms["islandRadius"] = radius;
				builder.Uniforms["dropBox"] = new float[4] { origin.X, origin.Y, size.Width, size.Height };
				builder.Uniforms["dropRadius"] = progress;
				builder.Uniforms["goo"] = from;
				builder.Uniforms["fill"] = new float[4]
				{
					(float)(int)fillColor.Red / 255f,
					(float)(int)fillColor.Green / 255f,
					(float)(int)fillColor.Blue / 255f,
					(float)(int)fillColor.Alpha / 255f
				};
				builder.Uniforms["fade"] = targetValue;
				builder.Uniforms["underIsland"] = (expanding ? 1f : 0f);
				return builder.Build();
			}
		}

		public void Dispose()
		{
			_generation++;
			_running = false;
			_completed = null;
			_shaderEffect?.Dispose();
			_shaderEffect = null;
			_renderer?.Dispose();
			_renderer = null;
			_window?.Dispose();
			_window = null;
		}
	}

	public static volatile bool AnimationsEnabled = true;

	public static volatile bool SuppressedByFullscreen;

	private static volatile bool _rendering;

	private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(20L);

	private static readonly TimeSpan _frameInterval = TimeSpan.FromSeconds(2L);

	private static int _idleGeneration;

	public static SKColor FillColor = new SKColor(11, 11, 12);

	private static readonly object _gate = new object();

	private static NativeRect _islandBounds;

	private static nint _islandWindowHandle;

	private static LiquidMorphRenderer? _renderer;

	public static bool Rendering => _rendering;

	public static NativeRect IslandBounds
	{
		get
		{
			lock (_gate)
			{
				return _islandBounds;
			}
		}
	}

	public static void SetIslandBounds(NativeRect islandBounds)
	{
		lock (_gate)
		{
			_islandBounds = islandBounds;
		}
	}

	public static nint GetIslandWindowHandle()
	{
		lock (_gate)
		{
			return _islandWindowHandle;
		}
	}

	public static void SetIslandWindowHandle(nint hwnd)
	{
		lock (_gate)
		{
			_islandWindowHandle = hwnd;
		}
	}

	public static void AnimateExpansion(NativeRect panelBounds, float cornerRadius, Action completed)
	{
		UiDispatcher.Post(() =>
		{
			NativeRect bounds = IslandBounds;
			if (!AnimationsEnabled || SuppressedByFullscreen || IsTooSmallToRender(bounds) || IsTooSmallToRender(panelBounds))
			{
				completed();
			}
			else
			{
				try
				{
					(_renderer ?? (_renderer = new LiquidMorphRenderer())).StartMorph(bounds, panelBounds, cornerRadius, true, completed);
				}
				catch (Exception exception)
				{
					HandleRenderFailure(exception);
					completed();
				}
				_ = ReleaseWhenIdleAsync(_idleTimeout);
			}
		});
	}

	public static void CancelExpansion(Action completed)
	{
		UiDispatcher.Post(() =>
		{
			_renderer?.CancelExpansion(completed);
		});
	}

	public static void AnimateCollapse(NativeRect panelBounds, float cornerRadius)
	{
		UiDispatcher.Post(() =>
		{
			NativeRect bounds = IslandBounds;
			if (AnimationsEnabled && !SuppressedByFullscreen && !IsTooSmallToRender(bounds) && !IsTooSmallToRender(panelBounds))
			{
				try
				{
					(_renderer ?? (_renderer = new LiquidMorphRenderer())).StartMorph(bounds, panelBounds, cornerRadius, false, null);
				}
				catch (Exception exception)
				{
					HandleRenderFailure(exception);
				}
				_ = ReleaseWhenIdleAsync(_frameInterval);
			}
		});
	}

	private static async Task ReleaseWhenIdleAsync(TimeSpan interval)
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
			await Task.Delay(_frameInterval);
		}
	}

	private static bool IsTooSmallToRender(NativeRect rect)
	{
		if (rect.Right - rect.Left >= 4)
		{
			return rect.Bottom - rect.Top < 4;
		}
		return true;
	}

	private static void HandleRenderFailure(Exception exception)
	{
		AppLogger.Log("Liquid morph: " + exception.Message);
		_renderer?.Dispose();
		_renderer = null;
		_rendering = false;
	}
}
