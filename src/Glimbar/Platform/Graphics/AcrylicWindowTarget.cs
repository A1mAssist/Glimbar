using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;
using WinRT;
using Windows.System;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Glimbar.Platform.Graphics;

internal sealed class AcrylicWindowTarget : IDisposable
{
	private struct DispatcherQueueOptions
	{
		public int Size;

		public int ThreadType;

		public int ApartmentType;
	}

	[ComImport]
	[Guid("29E691FA-4567-4DCA-B319-D0F207EB6807")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ICompositorDesktopInterop
	{
		nint CreateDesktopWindowTarget(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost);

		void EnsureOnThread(uint threadId);
	}

	private const int UseHostBackdropBrushAttribute = 17;

	private static nint _dispatcherQueueController;

	private readonly Compositor _compositor;

	private readonly DesktopWindowTarget _windowTarget;

	private readonly ContainerVisual _containerVisual;

	private readonly SpriteVisual _spriteVisual;

	private readonly SpriteVisual _companionVisual;

	private readonly CompositionRoundedRectangleGeometry _clipGeometry;

	private readonly CompositionRoundedRectangleGeometry _companionClipGeometry;

	private (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) _lastShape = (Offset: default, Size: default, Radius: -1f, Visible: false, Opacity: -1f);

	private (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) _lastCompanionShape = (Offset: default, Size: default, Radius: -1f, Visible: false, Opacity: -1f);

	public static bool IsSupported()
	{
		if (Environment.OSVersion.Version.Build < 22000)
		{
			return IsTestModeEnabled();
		}
		return true;
	}

	public static bool IsTestModeEnabled()
	{
		return Environment.GetEnvironmentVariable("GLIMBAR_ACRYLIC_TEST") == "1";
	}

	private AcrylicWindowTarget(nint hwnd)
	{
		_compositor = new Compositor();
		nint targetPointer = CastExtensions.As<ICompositorDesktopInterop>(_compositor).CreateDesktopWindowTarget(hwnd, false);
		try
		{
			_windowTarget = MarshalInterface<DesktopWindowTarget>.FromAbi(targetPointer);
		}
		finally
		{
			Marshal.Release(targetPointer);
		}
		_containerVisual = _compositor.CreateContainerVisual();
		CompositionBrush backdropBrush = IsTestModeEnabled()
			? _compositor.CreateColorBrush(Color.FromArgb(144, byte.MaxValue, 48, 48))
			: _compositor.CreateHostBackdropBrush();
		_spriteVisual = _compositor.CreateSpriteVisual();
		_spriteVisual.Brush = backdropBrush;
		_clipGeometry = _compositor.CreateRoundedRectangleGeometry();
		_spriteVisual.Clip = _compositor.CreateGeometricClip(_clipGeometry);
		_spriteVisual.IsVisible = false;
		_companionVisual = _compositor.CreateSpriteVisual();
		_companionVisual.Brush = backdropBrush;
		_companionClipGeometry = _compositor.CreateRoundedRectangleGeometry();
		_companionVisual.Clip = _compositor.CreateGeometricClip(_companionClipGeometry);
		_companionVisual.IsVisible = false;
		_containerVisual.Children.InsertAtTop(_spriteVisual);
		_containerVisual.Children.InsertAtTop(_companionVisual);
		_windowTarget.Root = _containerVisual;
	}

	public static AcrylicWindowTarget? TryCreate(nint hwnd)
	{
		if (!IsSupported() || hwnd == 0)
		{
			return null;
		}
		try
		{
			EnsureDispatcherQueue();
			if (!IsTestModeEnabled())
			{
				int enabled = 1;
				int hresult = Win32NativeApi.DwmSetWindowAttribute(hwnd, UseHostBackdropBrushAttribute, ref enabled, 4);
				if (hresult != 0)
				{
					AppLogger.Log($"Acrylic: DWM refused the host backdrop (0x{hresult:X8}); the island stays a plain tint.");
				}
			}
			return new AcrylicWindowTarget(hwnd);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Acrylic: " + exception.Message);
			return null;
		}
	}

	public void UpdateShape(SKRect bounds, float cornerRadius, bool isNotch, bool visible, float opacity = 1f)
	{
		UpdateVisual(_spriteVisual, _clipGeometry, bounds, cornerRadius, isNotch, visible, opacity, ref _lastShape);
	}

	public void UpdateCompanionShape(SKRect bounds, float cornerRadius, bool visible, float opacity = 1f)
	{
		UpdateVisual(_companionVisual, _companionClipGeometry, bounds, cornerRadius, false, visible, opacity, ref _lastCompanionShape);
	}

	private static void UpdateVisual(SpriteVisual visual, CompositionRoundedRectangleGeometry geometry,
		SKRect bounds, float cornerRadius, bool isNotch, bool visible, float opacity,
		ref (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) lastShape)
	{
		float top = isNotch ? bounds.Top - cornerRadius : bounds.Top;
		Vector2 offset = new(MathF.Round(bounds.Left), MathF.Round(top));
		Vector2 size = new(MathF.Round(bounds.Width), MathF.Round(bounds.Bottom - top));
		float radius = MathF.Round(cornerRadius * 2f) / 2f;
		opacity = Math.Clamp(opacity, 0f, 1f);
		visible &= size.X >= 1f && size.Y >= 1f && opacity > 0.001f;
		if ((offset, size, radius, visible, opacity) == lastShape)
		{
			return;
		}

		lastShape = (offset, size, radius, visible, opacity);
		visual.IsVisible = visible;
		visual.Opacity = opacity;
		if (visible)
		{
			visual.Offset = new Vector3(offset, 0f);
			visual.Size = size;
			geometry.Size = size;
			geometry.CornerRadius = new Vector2(radius, radius);
		}
	}

	public void Dispose()
	{
		try
		{
			_windowTarget.Root = null;
			_spriteVisual.Dispose();
			_companionVisual.Dispose();
			_clipGeometry.Dispose();
			_companionClipGeometry.Dispose();
			_containerVisual.Dispose();
			_windowTarget.Dispose();
			_compositor.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Acrylic dispose: " + exception.Message);
		}
	}

	private static void EnsureDispatcherQueue()
	{
		if ((object)DispatcherQueue.GetForCurrentThread() == null)
		{
			Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new DispatcherQueueOptions
			{
				Size = Marshal.SizeOf<DispatcherQueueOptions>(),
				ThreadType = 2,
				ApartmentType = 0
			}, out _dispatcherQueueController));
		}
	}

	[DllImport("CoreMessaging.dll", EntryPoint = "CreateDispatcherQueueController")]
	private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
}
