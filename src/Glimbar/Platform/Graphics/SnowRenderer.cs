using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Glimbar.Windowing;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Vortice.DirectComposition;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Graphics;

internal sealed class SnowRenderer : IDisposable
{
	private readonly Func<nint, bool>? _isOwnedTileWindow;

	private struct SnowPileCell
	{
		public float X;

		public float Y;

		public float VelocityX;

		public float VelocityY;

		public float Radius;

		public float Opacity;

		public float SwayPhase;

		public float SwayAmplitude;

		public float SwayAngularFrequency;

		public bool IsLoose;
	}

	internal sealed class SnowWidget(NativeRect bounds, ParticleEmissionField snowField, float horizontalInset, float scale)
	{
		public NativeRect Bounds { get; } = bounds;

		public ParticleEmissionField SnowField { get; } = snowField;

		public float HorizontalInset { get; } = horizontalInset;

		public float Scale { get; } = scale;

		private StringLightsRenderer? _lights;

		public bool LightsCreationAttempted { get; set; }

		public StringLightsRenderer? Lights
		{
			get
			{
				return _lights;
			}
			set
			{
				_lights = value;
			}
		}
	}

	private const float RenderScale = 0.5f;

	private const int MaxAmbientFlakes = 360;

	private const float AreaPerFlakeDipSquared = 6500f;

	private const float SnowDepositRadiusMultiplier = 2.4f;

	private const float MaxWidgetPileHeightDip = 16f;

	private const float MaxFloorPileHeightDip = 12f;

	private const float SnowCellWidthDip = 3f;

	private const float CursorInfluenceRadiusDip = 90f;

	private const float SweepRadiusDip = 18f;

	private const float SweepSpeedThresholdDipPerSecond = 60f;

	private const float InitialFillRatio = 0.65f;

	private const float DiffusionAmountDip = 0.9f;

	private const float WindAmplitudeDipPerSecond = 7f;

	private const float TaskbarInsetDip = 2f;

	private const float WidgetCornerRadiusDip = 16f;

	private static readonly string _testOptions = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SNOW") ?? "";

	private static readonly bool _drawEmptyFrame = _testOptions.Contains("empty");

	internal static readonly bool SkipRenderingForTesting = _testOptions.Contains("noframes");

	internal static readonly bool SkipWindowCreationForTesting = _testOptions.Contains("nowindow") || _testOptions.Contains("nowatch");

	internal static readonly bool SkipWidgetTrackingForTesting = _testOptions.Contains("nowatch");

	private static readonly bool _drawFlakes = !_testOptions.Contains("noflakes");

	private static readonly bool _drawPiles = !_testOptions.Contains("nopiles");

	private static readonly bool _drawDecorations = !_testOptions.Contains("nodecor");

	private readonly OverlayWindow _window;

	private readonly D3D12CompositionRenderer _renderer;

	private readonly float _dpiScale;

	private readonly int _screenWidth;

	private readonly int _screenHeight;

	private readonly SnowPileCell[] _flakes = new SnowPileCell[576];

	private readonly int _targetFlakeCount;

	private readonly ParticleEmissionField _floorSnow;

	private readonly Dictionary<nint, SnowWidget> _widgetsByWindow = new Dictionary<nint, SnowWidget>();

	private readonly HashSet<nint> _activeWidgetWindows = new HashSet<nint>();

	private readonly List<NativeRect> _taskbarBounds = new List<NativeRect>();

	private readonly List<(double From, double To)> _floorExclusionSpans = new List<(double, double)>();

	private readonly List<nint> _removedWidgetWindows = new List<nint>();

	private readonly SKPath _snowPath = new();

	private readonly Dictionary<float, SKShader> _pileShaders = new Dictionary<float, SKShader>();

	private static readonly SKColor[] PileGradientColors = [SKColors.White, new SKColor(230, 237, 246)];

	private readonly Action<SKCanvas> _drawFrameAction;

	private float _renderTimeSeconds;

	private bool _renderReduceMotion;

	private readonly SKPaint _pilePaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _pileShadowPaint = new SKPaint
	{
		IsAntialias = true,
		Color = new SKColor(0, 0, 0, 20)
	};

	private readonly SKPaint _flakePaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _softFlakePaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _flakeShadowPaint = new SKPaint
	{
		IsAntialias = true,
		Color = new SKColor(0, 0, 0, 22)
	};

	private readonly SKPaint _bulbGlowPaint = new SKPaint
	{
		IsAntialias = true
	};

	private int _flakeCount;

	private int _looseFlakeCount;

	private int _deviceGeneration;

	private bool _showDesktopActive;

	private bool _layoutInitialized;

	private bool _wasMotionReduced;

	public NativeRect ScreenBounds { get; }

	public bool IsCovered { get; private set; }

	public bool HasRenderFailure { get; set; }

	public bool NeedsTopmostRefresh { get; set; } = true;

	public double LastVisibilityCheckSeconds { get; private set; } = double.NegativeInfinity;

	public SnowRenderer(NativeRect screenBounds, Random random, Func<nint, bool>? isOwnedTileWindow = null)
	{
		_isOwnedTileWindow = isOwnedTileWindow;
		this.ScreenBounds = screenBounds;
		_drawFrameAction = DrawFrameCanvas;
		_screenWidth = screenBounds.Right - screenBounds.Left;
		_screenHeight = screenBounds.Bottom - screenBounds.Top;
		OverlayWindow overlay = new OverlayWindow();
		overlay.QuitOnDestroy = false;
		_window = overlay;
		_renderer = new D3D12CompositionRenderer();
		try
		{
			_window.Create(screenBounds.Left, screenBounds.Top, _screenWidth, _screenHeight);
			if (!_testOptions.Contains("top"))
			{
				TopmostWindowPlacement.MoveToBottom(_window.Handle);
			}
			_dpiScale = _window.GetDpiScale();
			_renderer.Initialize(_window.Handle, Math.Max(1, (int)MathF.Ceiling((float)_screenWidth * 0.5f)), Math.Max(1, (int)MathF.Ceiling((float)_screenHeight * 0.5f)));
			UpdateCompositionTransform();
		}
		catch
		{
			_renderer.Dispose();
			_window.Dispose();
			throw;
		}
		_softFlakePaint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.1f * _dpiScale);
		_bulbGlowPaint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.4f * _dpiScale);
		_floorSnow = new ParticleEmissionField(_screenWidth, 3f * _dpiScale, MaxFloorPileHeightDip * _dpiScale, 0.0, 0.35, screenBounds.Left);
		SeedSnowPile(_floorSnow, random);
		_targetFlakeCount = Math.Clamp((int)((float)(_screenWidth * _screenHeight) / (_dpiScale * _dpiScale) / AreaPerFlakeDipSquared), 40, MaxAmbientFlakes);
		while (_flakeCount < _targetFlakeCount)
		{
			_flakes[_flakeCount++] = CreateFlake(random, true);
		}
	}

	public void RefreshVisibility(double nowSeconds)
	{
		LastVisibilityCheckSeconds = nowSeconds;
		nint hwnd = _window.Handle;
		bool showDesktop = TopmostWindowPlacement.IsShowDesktopActive;
		if (showDesktop != _showDesktopActive)
		{
			if (showDesktop)
			{
				TopmostWindowPlacement.PlaceAboveDesktop(hwnd);
			}
			else
			{
				TopmostWindowPlacement.MoveToBottom(hwnd);
			}
			_showDesktopActive = showDesktop;
			NeedsTopmostRefresh = true;
		}
		else if (showDesktop && !TopmostWindowPlacement.IsAboveDesktop(hwnd))
		{
			TopmostWindowPlacement.PlaceAboveDesktop(hwnd);
			NeedsTopmostRefresh = true;
		}
		bool covered = !HasVisibleDesktopSample();
		if (covered != IsCovered && TaskbarActivator.LoopDebugEnabled)
		{
			PlatformLog.Log($"Desktop snow: the screen at ({ScreenBounds.Left},{ScreenBounds.Top}) is {(covered ? "covered: no frames" : "showing: snowing")}");
		}
		IsCovered = covered;
	}

	private bool HasVisibleDesktopSample()
	{
		for (int index = 0; index < 4; index++)
		{
			for (int loopIndex = 0; loopIndex < 4; loopIndex++)
			{
				if (IsDesktopOrWidgetWindow(Win32NativeApi.GetAncestor(Win32NativeApi.WindowFromPoint(new PixelPoint
				{
					X = ScreenBounds.Left + (int)((double)_screenWidth * ((double)loopIndex + 0.5) / 4.0),
					Y = ScreenBounds.Top + (int)((double)_screenHeight * ((double)index + 0.5) / 4.0)
				}), 2u)))
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool IsDesktopOrWidgetWindow(nint hwnd)
	{
		if (hwnd == 0)
			return false;
		if (_isOwnedTileWindow?.Invoke(hwnd) == true)
			return true;
		char[] classBuffer = new char[32];
		int length = Win32NativeApi.GetClassName(hwnd, classBuffer, classBuffer.Length);
		ReadOnlySpan<char> className = classBuffer.AsSpan(0, Math.Max(0, length));
		return className.SequenceEqual("Progman") || className.SequenceEqual("WorkerW");
	}

	public bool UpdateSimulation(float deltaSeconds, float timeSeconds, IReadOnlyList<SnowLedge> ledges, IReadOnlyList<SnowBar> bars, PixelPoint? cursorPosition, Vector2 cursorVelocity, Random random, bool reduceMotion)
	{
		bool layoutChanged = SyncWidgetLedges(ledges, random, reduceMotion) || !_layoutInitialized;
		if (UpdateTaskbarObstacles(bars))
		{
			if (reduceMotion)
			{
				SeedSnowPile(_floorSnow, random);
			}
			layoutChanged = true;
		}
		_layoutInitialized = true;
		if (reduceMotion)
		{
			_flakeCount = 0;
			_looseFlakeCount = 0;
			layoutChanged |= !_wasMotionReduced;
			_wasMotionReduced = true;
			return layoutChanged;
		}
		_wasMotionReduced = false;
		Vector2? localCursor = GetLocalCursorPosition(cursorPosition);
		AdvanceFlakes(deltaSeconds, timeSeconds, localCursor, cursorVelocity, random);
		if (localCursor.HasValue)
		{
			Vector2 cursor = localCursor.GetValueOrDefault();
			if (cursorVelocity.Length() > SweepSpeedThresholdDipPerSecond * _dpiScale)
			{
				SweepSnowAtCursor(cursor, cursorVelocity, deltaSeconds, random);
			}
		}
		float diffusion = DiffusionAmountDip * _dpiScale;
		foreach (SnowWidget widget in _widgetsByWindow.Values)
		{
			widget.SnowField.Diffuse(diffusion);
		}
		_floorSnow.Diffuse(diffusion);
		return true;
	}

	private Vector2? GetLocalCursorPosition(PixelPoint? screenCursor)
	{
		if (screenCursor.HasValue)
		{
			PixelPoint position = screenCursor.GetValueOrDefault();
			if (position.X >= ScreenBounds.Left && position.X < ScreenBounds.Right && position.Y >= ScreenBounds.Top && position.Y < ScreenBounds.Bottom)
			{
				if (!IsDesktopOrWidgetWindow(Win32NativeApi.GetAncestor(Win32NativeApi.WindowFromPoint(position), 2u)))
				{
					return null;
				}
				return new Vector2(position.X - ScreenBounds.Left, position.Y - ScreenBounds.Top);
			}
		}
		return null;
	}

	private bool UpdateTaskbarObstacles(IReadOnlyList<SnowBar> bars)
	{
		_taskbarBounds.Clear();
		_floorExclusionSpans.Clear();
		float inset = TaskbarInsetDip * _dpiScale;
		foreach (SnowBar bar in bars)
		{
			NativeRect? body = bar.Body;
			if (!body.HasValue)
			{
				continue;
			}
			NativeRect screenRect = body.GetValueOrDefault();
			if (bar.Screen.Left < ScreenBounds.Right && bar.Screen.Right > ScreenBounds.Left && bar.Screen.Top < ScreenBounds.Bottom && bar.Screen.Bottom > ScreenBounds.Top)
			{
				NativeRect localRect = new NativeRect
				{
					Left = screenRect.Left - ScreenBounds.Left,
					Top = screenRect.Top - ScreenBounds.Top,
					Right = screenRect.Right - ScreenBounds.Left,
					Bottom = screenRect.Bottom - ScreenBounds.Top
				};
				_taskbarBounds.Add(localRect);
				if (localRect.Bottom >= _screenHeight - 1 && (float)(localRect.Right - localRect.Left) > 2f * inset)
				{
					_floorExclusionSpans.Add(((float)localRect.Left + inset, (float)localRect.Right - inset));
				}
			}
		}
		return _floorSnow.ApplySpans(_floorExclusionSpans);
	}

	private bool SyncWidgetLedges(IReadOnlyList<SnowLedge> ledges, Random random, bool reduceMotion)
	{
		bool changed = false;
		_activeWidgetWindows.Clear();
		foreach (SnowLedge ledge in ledges)
		{
			int centerX = (ledge.Rect.Left + ledge.Rect.Right) / 2;
			if (centerX < ScreenBounds.Left || centerX >= ScreenBounds.Right || ledge.Rect.Top < ScreenBounds.Top || ledge.Rect.Top >= ScreenBounds.Bottom)
			{
				continue;
			}
			_activeWidgetWindows.Add(ledge.Window);
			if (_widgetsByWindow.TryGetValue(ledge.Window, out SnowWidget? previousWidget))
			{
				if (BoundsEqual(previousWidget.Bounds, ledge.Rect))
				{
					continue;
				}
				if (!reduceMotion)
				{
					ReleaseWidgetSnow(previousWidget, random);
				}
			}
			SnowWidget widget = CreateSnowWidget(ledge, !_layoutInitialized | reduceMotion, random);
			StringLightsRenderer? lights = previousWidget?.Lights;
			if (lights != null)
			{
				if (lights.MatchesWidthAndScale(widget.Bounds.Right - widget.Bounds.Left, widget.Scale))
				{
					widget.Lights = lights;
					widget.LightsCreationAttempted = true;
					PositionWidgetLights(widget);
				}
				else
				{
					lights.Dispose();
				}
			}
			_widgetsByWindow[ledge.Window] = widget;
			changed = true;
		}
		_removedWidgetWindows.Clear();
		foreach (nint hwnd in _widgetsByWindow.Keys)
		{
			if (!_activeWidgetWindows.Contains(hwnd))
			{
				_removedWidgetWindows.Add(hwnd);
			}
		}
		foreach (nint hwnd in _removedWidgetWindows)
		{
			if (!reduceMotion)
			{
				ReleaseWidgetSnow(_widgetsByWindow[hwnd], random);
			}
			_widgetsByWindow[hwnd].Lights?.Dispose();
			_widgetsByWindow.Remove(hwnd);
			changed = true;
		}
		return changed;
	}

	private SnowWidget CreateSnowWidget(SnowLedge ledge, bool seedPile, Random random)
	{
		int width = ledge.Rect.Right - ledge.Rect.Left;
		float horizontalInset = Math.Min(ledge.CornerPx * 0.45f, (float)width / 4f);
		ParticleEmissionField snowField = new ParticleEmissionField((float)width - 2f * horizontalInset, 3f * _dpiScale, 16f * _dpiScale, (double)ledge.CornerPx * 0.8 + (double)(6f * _dpiScale), 0.3, (int)(ledge.Window & 0x7FFFFFFF));
		if (seedPile)
		{
			SeedSnowPile(snowField, random);
		}
		return new SnowWidget(ledge.Rect, snowField, horizontalInset, ledge.CornerPx / 16f);
	}

	private static bool BoundsEqual(NativeRect first, NativeRect second)
	{
		if (first.Left == second.Left && first.Top == second.Top && first.Right == second.Right)
		{
			return first.Bottom == second.Bottom;
		}
		return false;
	}

	private static void SeedSnowPile(ParticleEmissionField snowField, Random random)
	{
		for (int index = 0; index < snowField.GetCellCount(); index++)
		{
			snowField.TryAdd(((double)index + 0.5) * snowField.CellWidth, snowField.GetCellCapacity(index) * InitialFillRatio * (0.7 + 0.6 * random.NextDouble()));
		}
		for (int index = 0; index < 4; index++)
		{
			snowField.Diffuse(1.0);
		}
	}

	private void AdvanceFlakes(float deltaSeconds, float timeSeconds, Vector2? cursorPosition, Vector2 cursorVelocity, Random random)
	{
		float wind = (WindAmplitudeDipPerSecond * MathF.Sin(timeSeconds * 0.11f) + 4f * MathF.Sin(timeSeconds * 0.037f + 1.3f)) * _dpiScale;
		float influenceRadius = CursorInfluenceRadiusDip * _dpiScale;
		float velocityBlend = MathF.Min(1f, deltaSeconds * 1.6f);
		float swirlDirection = ((cursorVelocity.X >= 0f) ? 1f : (-1f));
		for (int index = 0; index < _flakeCount; index++)
		{
			ref SnowPileCell flake = ref _flakes[index];
			flake.VelocityX += (wind + flake.SwayAmplitude * MathF.Cos(timeSeconds * flake.SwayAngularFrequency + flake.SwayPhase) - flake.VelocityX) * velocityBlend;
			flake.VelocityY += ((22f + flake.Radius / _dpiScale * 11f) * _dpiScale - flake.VelocityY) * velocityBlend;
			if (cursorPosition.HasValue)
			{
				Vector2 cursor = cursorPosition.GetValueOrDefault();
				float offsetX = flake.X - cursor.X;
				float offsetY = flake.Y - cursor.Y;
				float distanceSquared = offsetX * offsetX + offsetY * offsetY;
				if (distanceSquared < influenceRadius * influenceRadius && distanceSquared > 0.01f)
				{
					float distance = MathF.Sqrt(distanceSquared);
					float falloff = 1f - distance / influenceRadius;
					float impulse = falloff * falloff * deltaSeconds * _dpiScale;
					flake.VelocityX += (offsetX / distance * 900f - offsetY / distance * 420f * swirlDirection) * impulse + cursorVelocity.X * 2.2f * falloff * deltaSeconds;
					flake.VelocityY += (offsetY / distance * 900f + offsetX / distance * 420f * swirlDirection) * impulse + cursorVelocity.Y * 2.2f * falloff * deltaSeconds;
				}
			}
			float previousY = flake.Y;
			flake.X += flake.VelocityX * deltaSeconds;
			flake.Y += flake.VelocityY * deltaSeconds;
			if (flake.X < -20f)
			{
				flake.X += _screenWidth + 40;
			}
			else if (flake.X > (float)(_screenWidth + 20))
			{
				flake.X -= _screenWidth + 40;
			}
			if (TryLandFlake(ref flake, previousY) || !(flake.Y <= (float)_screenHeight + flake.Radius) || !(flake.Y > (float)(-_screenHeight)))
			{
				if (flake.IsLoose)
				{
					_looseFlakeCount--;
					_flakes[index--] = _flakes[--_flakeCount];
				}
				else
				{
					flake = CreateFlake(random, false);
				}
			}
		}
		if (_flakeCount - _looseFlakeCount < _targetFlakeCount && _flakeCount < _flakes.Length && random.NextDouble() < 0.5)
		{
			_flakes[_flakeCount++] = CreateFlake(random, false);
		}
	}

	private bool TryLandFlake(ref SnowPileCell flake, float previousY)
	{
		if (flake.VelocityY <= 0f)
		{
			return false;
		}
		float contactY = flake.Y + flake.Radius * 0.5f;
		float previousContactY = previousY + flake.Radius * 0.5f;
		foreach (SnowWidget widget in _widgetsByWindow.Values)
		{
			float pileX = flake.X - ((float)(widget.Bounds.Left - ScreenBounds.Left) + widget.HorizontalInset);
			if (!(pileX < 0f) && !((double)pileX > widget.SnowField.Width))
			{
				float surfaceY = (float)(widget.Bounds.Top - ScreenBounds.Top) - (float)widget.SnowField.Sample(pileX);
				if (previousContactY <= surfaceY + 0.5f && contactY >= surfaceY)
				{
					return widget.SnowField.TryAdd(pileX, flake.Radius * 2.4f);
				}
			}
		}
		foreach (NativeRect bar in _taskbarBounds)
		{
			if (flake.X >= (float)bar.Left && flake.X <= (float)bar.Right && contactY >= (float)bar.Top && flake.Y <= (float)bar.Bottom)
			{
				return true;
			}
		}
		if (contactY < (float)_screenHeight - (float)_floorSnow.Sample(flake.X))
		{
			return false;
		}
		_floorSnow.TryAdd(flake.X, flake.Radius * 2.4f * 0.6f);
		return true;
	}

	private void SweepSnowAtCursor(Vector2 cursor, Vector2 cursorVelocity, float deltaSeconds, Random random)
	{
		float radius = SweepRadiusDip * _dpiScale;
		float amount = MathF.Min(cursorVelocity.Length() * deltaSeconds * 0.6f, 6f * _dpiScale);
		foreach (SnowWidget widget in _widgetsByWindow.Values)
		{
			float originX = (float)(widget.Bounds.Left - ScreenBounds.Left) + widget.HorizontalInset;
			int baselineY = widget.Bounds.Top - ScreenBounds.Top;
			if (!(cursor.X < originX - radius) && !((double)cursor.X > (double)originX + widget.SnowField.Width + (double)radius) && !(cursor.Y < (float)baselineY - 26f * _dpiScale) && !(cursor.Y > (float)baselineY + 8f * _dpiScale))
			{
				ScatterSweptSnow(widget.SnowField.DrainAround(cursor.X - originX, radius, amount), widget.SnowField, originX, baselineY, cursorVelocity, random);
			}
		}
		if (cursor.Y >= (float)_screenHeight - 22f * _dpiScale)
		{
			ScatterSweptSnow(_floorSnow.DrainAround(cursor.X, radius, amount), _floorSnow, 0f, _screenHeight, cursorVelocity, random);
		}
	}

	private void ScatterSweptSnow(List<(double X, double Amount)> removed, ParticleEmissionField snowField, float originX, float baselineY, Vector2 cursorVelocity, Random random)
	{
		foreach (var (x, amount) in removed)
		{
			int flakeCount = Math.Min(3, (int)Math.Ceiling(amount / (1.4 * (double)_dpiScale)));
			for (int index = 0; index < flakeCount; index++)
			{
				if (_flakeCount >= _flakes.Length)
				{
					break;
				}
				SnowPileCell flake = CreateFlake(random, false);
				flake.X = originX + (float)x + (float)(random.NextDouble() - 0.5) * (float)snowField.CellWidth;
				flake.Y = baselineY - (float)snowField.Sample(x) - 1f;
				flake.Radius = (1f + 1.2f * (float)random.NextDouble()) * _dpiScale;
				flake.Opacity = 0.92f;
				flake.VelocityX = cursorVelocity.X * 0.45f + (float)(random.NextDouble() - 0.5) * 100f * _dpiScale;
				flake.VelocityY = cursorVelocity.Y * 0.3f - (30f + 80f * (float)random.NextDouble()) * _dpiScale;
				flake.IsLoose = true;
				_looseFlakeCount++;
				_flakes[_flakeCount++] = flake;
			}
		}
	}

	private void ReleaseWidgetSnow(SnowWidget widget, Random random)
	{
		float originX = (float)(widget.Bounds.Left - ScreenBounds.Left) + widget.HorizontalInset;
		int baselineY = widget.Bounds.Top - ScreenBounds.Top;
		foreach (var (x, amount) in widget.SnowField.DrainAll())
		{
			int flakeCount = Math.Min(2, (int)Math.Ceiling(amount / (double)(2f * _dpiScale)));
			for (int index = 0; index < flakeCount; index++)
			{
				if (_flakeCount >= _flakes.Length)
				{
					break;
				}
				SnowPileCell flake = CreateFlake(random, false);
				flake.X = originX + (float)x;
				flake.Y = (float)baselineY - (float)(random.NextDouble() * amount);
				flake.VelocityX = (float)(random.NextDouble() - 0.5) * 40f * _dpiScale;
				flake.VelocityY = (float)random.NextDouble() * 20f * _dpiScale;
				flake.IsLoose = true;
				_looseFlakeCount++;
				_flakes[_flakeCount++] = flake;
			}
		}
	}

	private SnowPileCell CreateFlake(Random random, bool distributeAcrossScreen)
	{
		bool largeFlake = random.NextDouble() < 0.05;
		float sizeSample = (float)random.NextDouble();
		float radiusDip = (largeFlake ? (3.2f + 1.4f * (float)random.NextDouble()) : (0.9f + 2.2f * sizeSample * sizeSample));
		return new SnowPileCell
		{
			X = (float)random.NextDouble() * (float)_screenWidth,
			Y = (distributeAcrossScreen ? ((float)random.NextDouble() * (float)_screenHeight) : ((0f - (radiusDip + 40f * (float)random.NextDouble())) * _dpiScale)),
			Radius = radiusDip * _dpiScale,
			Opacity = (largeFlake ? (0.5f + 0.25f * (float)random.NextDouble()) : (0.6f + 0.38f * (float)random.NextDouble())),
			SwayPhase = (float)random.NextDouble() * (MathF.PI * 2f),
			SwayAmplitude = (8f + 14f * (float)random.NextDouble()) * _dpiScale,
			SwayAngularFrequency = 0.4f + 0.7f * (float)random.NextDouble(),
			VelocityY = (22f + radiusDip * 11f) * _dpiScale
		};
	}

	public void RenderFrame(float timeSeconds, bool reduceMotion)
	{
		_renderTimeSeconds = timeSeconds;
		_renderReduceMotion = reduceMotion;
		if (_renderer.IsDeviceLost())
		{
			_renderer.RecreateDevice();
		}
		if (_renderer.DeviceGeneration != _deviceGeneration)
		{
			UpdateCompositionTransform();
			foreach (SnowWidget widget in _widgetsByWindow.Values)
			{
				widget.Lights?.Dispose();
				widget.Lights = null;
				widget.LightsCreationAttempted = false;
			}
		}
		if (_drawDecorations && !_drawEmptyFrame)
		{
			foreach (SnowWidget widget in _widgetsByWindow.Values)
			{
				EnsureWidgetLights(widget);
			}
		}
		_renderer.RenderFrame(_drawFrameAction, null);
	}

	private void DrawFrameCanvas(SKCanvas canvas)
	{
		canvas.Clear(_testOptions.Contains("red") ? new SKColor(byte.MaxValue, 0, 0, 64) : SKColors.Transparent);
		if (_drawEmptyFrame)
		{
			return;
		}
		canvas.Save();
		canvas.Scale((float)_renderer.Width / (float)_screenWidth, (float)_renderer.Height / (float)_screenHeight);
		if (_drawPiles)
		{
			foreach (SnowWidget widget in _widgetsByWindow.Values)
			{
				if (!widget.SnowField.IsEmpty())
				{
					DrawSnowPile(canvas, widget.SnowField,
						(float)(widget.Bounds.Left - ScreenBounds.Left) + widget.HorizontalInset,
						(float)(widget.Bounds.Top - ScreenBounds.Top) + 1.5f * _dpiScale);
				}
			}
			if (!_floorSnow.IsEmpty())
			{
				DrawSnowPile(canvas, _floorSnow, 0f, _screenHeight + 1);
			}
		}
		if (!_renderReduceMotion)
		{
			foreach (SnowWidget widget in _widgetsByWindow.Values)
			{
				DrawBulbGlows(canvas, widget, _renderTimeSeconds);
			}
		}
		if (_drawFlakes)
		{
			DrawFlakes(canvas);
		}
		canvas.Restore();
	}

	private void EnsureWidgetLights(SnowWidget widget)
	{
		if (widget.LightsCreationAttempted)
		{
			return;
		}
		widget.LightsCreationAttempted = true;
		try
		{
			widget.Lights = StringLightsRenderer.TryCreate(_renderer, widget.Bounds.Right - widget.Bounds.Left, widget.Scale);
			PositionWidgetLights(widget);
		}
		catch (Exception exception) when (!_renderer.IsDeviceLost())
		{
			PlatformLog.Log("Desktop snow: a widget's lights could not be made (" + exception.Message + "); it goes without");
		}
	}

	private void PositionWidgetLights(SnowWidget widget)
	{
		widget.Lights?.SetPlacement(widget.Bounds.Left - ScreenBounds.Left, widget.Bounds.Top - ScreenBounds.Top, new Vector2((float)_screenWidth / (float)_renderer.Width, (float)_screenHeight / (float)_renderer.Height));
	}

	private void DrawBulbGlows(SKCanvas canvas, SnowWidget widget, float timeSeconds)
	{
		StringLightsRenderer? lights = widget.Lights;
		if (lights != null)
		{
			SKPoint origin = new SKPoint(widget.Bounds.Left - ScreenBounds.Left, widget.Bounds.Top - ScreenBounds.Top);
			float radius = 2.6f * lights.Scale;
			for (int index = 0; index < lights.Bulbs.Count; index++)
			{
				var (position, color) = lights.Bulbs[index];
				float brightness = 0.5f + 0.5f * MathF.Sin(timeSeconds * 2.1f + (float)index * 1.7f);
				_bulbGlowPaint.Color = color.WithAlpha((byte)(24f + 88f * brightness));
				canvas.DrawCircle(origin + position, radius, _bulbGlowPaint);
			}
		}
	}

#pragma warning disable CS0618 // Reuse one native path instead of building one for every snow pile.
	private void DrawSnowPile(SKCanvas canvas, ParticleEmissionField snowField, float originX, float baselineY)
	{
		_snowPath.Rewind();
		float cellWidth = (float)snowField.CellWidth;
		_snowPath.MoveTo(originX, baselineY);
		_snowPath.LineTo(originX, baselineY - (float)snowField.GetCellEmission(0));
		for (int index = 0; index + 1 < snowField.GetCellCount(); index++)
		{
			float centerX = originX + ((float)index + 0.5f) * cellWidth;
			float currentY = baselineY - (float)snowField.GetCellEmission(index);
			float nextY = baselineY - (float)snowField.GetCellEmission(index + 1);
			_snowPath.QuadTo(centerX, currentY, centerX + cellWidth / 2f, (currentY + nextY) / 2f);
		}
		_snowPath.LineTo(originX + (float)snowField.Width, baselineY - (float)snowField.GetCellEmission(snowField.GetCellCount() - 1));
		_snowPath.LineTo(originX + (float)snowField.Width, baselineY);
		_snowPath.Close();
		for (int index = 1; index <= 2; index++)
		{
			canvas.Save();
			canvas.Translate(0f, 0.8f * (float)index * _dpiScale);
			canvas.DrawPath(_snowPath, _pileShadowPaint);
			canvas.Restore();
		}
		float gradientTop = baselineY - 16f * _dpiScale;
		bool ownsShader = false;
		if (!_pileShaders.TryGetValue(baselineY, out SKShader? shader))
		{
			shader = SKShader.CreateLinearGradient(new SKPoint(0f, gradientTop), new SKPoint(0f, baselineY),
				PileGradientColors, SKShaderTileMode.Clamp);
			if (_pileShaders.Count < 32)
			{
				_pileShaders[baselineY] = shader;
			}
			else
			{
				ownsShader = true;
			}
		}
		try
		{
			_pilePaint.Shader = shader;
			canvas.DrawPath(_snowPath, _pilePaint);
		}
		finally
		{
			_pilePaint.Shader = null;
			if (ownsShader)
			{
				shader.Dispose();
			}
		}
	}
#pragma warning restore CS0618

	private void DrawFlakes(SKCanvas canvas)
	{
		float shadowOffset = 0.6f * _dpiScale;
		float shadowExpansion = 0.7f * _dpiScale;
		for (int index = 0; index < _flakeCount; index++)
		{
			ref SnowPileCell flake = ref _flakes[index];
			if (!(flake.Y < 0f - flake.Radius) && !(flake.Y > (float)_screenHeight + flake.Radius))
			{
				canvas.DrawCircle(flake.X, flake.Y + shadowOffset, flake.Radius + shadowExpansion, _flakeShadowPaint);
				SKPaint paint = ((flake.Radius > 3f * _dpiScale) ? _softFlakePaint : _flakePaint);
				paint.Color = SKColors.White.WithAlpha((byte)(flake.Opacity * 255f));
				canvas.DrawCircle(flake.X, flake.Y, flake.Radius, paint);
			}
		}
	}

	private void UpdateCompositionTransform()
	{
		IDCompositionVisual2 visual = _renderer.IDCompositionVisual2;
		visual.SetTransform(Matrix3x2.CreateScale((float)_screenWidth / (float)_renderer.Width, (float)_screenHeight / (float)_renderer.Height));
		visual.SetBitmapInterpolationMode(BitmapInterpolationMode.Linear);
		_renderer.CommitComposition();
		_deviceGeneration = _renderer.DeviceGeneration;
	}

	public string DescribeFrame()
	{
		return $"screen ({ScreenBounds.Left},{ScreenBounds.Top}) {(IsCovered ? "covered" : "showing")}, {_flakeCount} flakes ({_looseFlakeCount} loose), {_widgetsByWindow.Count} widget piles ({_widgetsByWindow.Values.Sum((SnowWidget widget) => widget.SnowField.GetTotalEmission()) / (double)_dpiScale:0} dip of snow), floor {_floorSnow.GetTotalEmission() / (double)_dpiScale:0} dip, frame {_renderer.GetTotalRenderMilliseconds():0.00} ms";
	}

	public void Dispose()
	{
		foreach (SnowWidget widget in _widgetsByWindow.Values)
		{
			widget.Lights?.Dispose();
		}
		_renderer.Dispose();
		_window.Dispose();
		foreach (SKShader shader in _pileShaders.Values)
		{
			shader.Dispose();
		}
		_pileShaders.Clear();
		_snowPath.Dispose();
		_pilePaint.Dispose();
		_pileShadowPaint.Dispose();
		_flakePaint.Dispose();
		_softFlakePaint.Dispose();
		_flakeShadowPaint.Dispose();
		_bulbGlowPaint.Dispose();
	}
}
