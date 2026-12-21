using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Glimbar.Scene;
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

	private struct AccentPolicy
	{
		public int State;
		public int Flags;
		public uint GradientColor;
		public int AnimationId;
	}

	private struct WindowCompositionAttributeData
	{
		public int Attribute;
		public nint Data;
		public int Size;
	}

	private const int UseHostBackdropBrushAttribute = 17;
	private const int AccentPolicyAttribute = 19;
	private const int AccentDisabled = 0;
	private const int AccentEnableAcrylicBlurBehind = 4;
	private const uint LegacyAcrylicTint = 0x281A1818u;

	private static nint _dispatcherQueueController;

	private readonly nint _hwnd;
	private readonly bool _legacySwca;
	private readonly Compositor? _compositor;
	private readonly DesktopWindowTarget? _windowTarget;
	private readonly ContainerVisual? _containerVisual;
	private readonly SpriteVisual? _spriteVisual;
	private readonly SpriteVisual? _companionVisual;
	private readonly CompositionRoundedRectangleGeometry? _clipGeometry;
	private readonly CompositionRoundedRectangleGeometry? _companionClipGeometry;

	private (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) _lastShape = (default, default, -1f, false, -1f);
	private (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) _lastCompanionShape = (default, default, -1f, false, -1f);
	private bool _legacyRegionFailed;
	private bool _disposed;

	public bool IsHealthy => !_disposed && !_legacyRegionFailed;

	public static bool IsSupported() =>
		IsTestModeEnabled() || Environment.OSVersion.Version.Build >= 19041;

	public static bool IsTestModeEnabled() => Environment.GetEnvironmentVariable("GLIMBAR_ACRYLIC_TEST") == "1";

	private static bool UsesLegacyBackdrop() => !IsTestModeEnabled() && Environment.OSVersion.Version.Build < 22000;

	private AcrylicWindowTarget(nint hwnd)
	{
		_hwnd = hwnd;
		_legacySwca = UsesLegacyBackdrop();
		if (_legacySwca)
			return;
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
		_containerVisual!.Children.InsertAtTop(_spriteVisual!);
		_containerVisual.Children.InsertAtTop(_companionVisual!);
		_windowTarget!.Root = _containerVisual;
	}

	public static AcrylicWindowTarget? TryCreate(nint hwnd)
	{
		if (!IsSupported() || hwnd == 0)
			return null;
		bool legacy = UsesLegacyBackdrop();
		try
		{
			if (legacy)
			{
				if (!SetLegacyAccent(hwnd, enabled: true))
				{
					PlatformLog.Log("Acrylic: Windows 10 composition backdrop was refused; the island stays a plain tint.");
					return null;
				}
			}
			else
			{
				EnsureDispatcherQueue();
				if (!IsTestModeEnabled())
				{
					int enabled = 1;
					int hresult = Win32NativeApi.DwmSetWindowAttribute(hwnd, UseHostBackdropBrushAttribute, ref enabled, 4);
					if (hresult != 0)
					{
						PlatformLog.Log($"Acrylic: DWM refused the host backdrop (0x{hresult:X8}); the island stays a plain tint.");
						return null;
					}
				}
			}
			return new AcrylicWindowTarget(hwnd);
		}
		catch (Exception exception)
		{
			if (legacy)
				SetLegacyAccent(hwnd, enabled: false);
			PlatformLog.Log("Acrylic: " + exception.Message);
			return null;
		}
	}

	public void UpdateShape(SKRect bounds, float cornerRadius, bool isNotch, bool visible, float opacity = 1f, IslandSide side = IslandSide.Top)
	{
		if (_disposed)
			return;
		var shape = Normalize(bounds, cornerRadius, isNotch, visible, opacity, side);
		if (shape == _lastShape)
			return;
		_lastShape = shape;
		if (_legacySwca)
			UpdateLegacyRegion();
		else
			UpdateVisual(_spriteVisual!, _clipGeometry!, shape);
	}

	public void UpdateCompanionShape(SKRect bounds, float cornerRadius, bool visible, float opacity = 1f)
	{
		if (_disposed)
			return;
		var shape = Normalize(bounds, cornerRadius, isNotch: false, visible: visible, opacity: opacity);
		if (shape == _lastCompanionShape)
			return;
		_lastCompanionShape = shape;
		if (_legacySwca)
			UpdateLegacyRegion();
		else
			UpdateVisual(_companionVisual!, _companionClipGeometry!, shape);
	}

	private static (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) Normalize(
		SKRect bounds, float cornerRadius, bool isNotch, bool visible, float opacity, IslandSide side = IslandSide.Top)
	{
		float left = bounds.Left, top = bounds.Top, right = bounds.Right, bottom = bounds.Bottom;
		if (isNotch)
		{
			switch (side)
			{
				case IslandSide.Bottom: bottom += cornerRadius; break;
				case IslandSide.Left: left -= cornerRadius; break;
				case IslandSide.Right: right += cornerRadius; break;
				default: top -= cornerRadius; break;
			}
		}
		Vector2 offset = new(MathF.Round(left), MathF.Round(top));
		Vector2 size = new(MathF.Round(right - left), MathF.Round(bottom - top));
		float radius = MathF.Round(cornerRadius * 2f) / 2f;
		opacity = Math.Clamp(opacity, 0f, 1f);
		visible &= size.X >= 1f && size.Y >= 1f && opacity > 0.001f;
		return (offset, size, radius, visible, opacity);
	}

	private static void UpdateVisual(
		SpriteVisual visual, CompositionRoundedRectangleGeometry geometry,
		(Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) shape)
	{
		visual.IsVisible = shape.Visible;
		visual.Opacity = shape.Opacity;
		if (!shape.Visible)
			return;
		visual.Offset = new Vector3(shape.Offset, 0f);
		visual.Size = shape.Size;
		geometry.Size = shape.Size;
		geometry.CornerRadius = new Vector2(shape.Radius, shape.Radius);
	}

	private void UpdateLegacyRegion()
	{
		nint region = CreateRectRgn(0, 0, 0, 0);
		if (region == 0)
		{
			FailLegacyRegion();
			return;
		}
		bool built = (!_lastShape.Visible || UnionRounded(region, _lastShape))
			&& (!_lastCompanionShape.Visible || UnionRounded(region, _lastCompanionShape));
		if (!built)
		{
			DeleteObject(region);
			FailLegacyRegion();
			return;
		}
		if (SetWindowRgn(_hwnd, region, true) == 0)
		{
			DeleteObject(region);
			FailLegacyRegion();
		}
	}

	private void FailLegacyRegion()
	{
		_legacyRegionFailed = true;
		SetLegacyAccent(_hwnd, enabled: false);
		PlatformLog.Log("Acrylic: Windows 10 could not clip the backdrop to the island shape; the island falls back to its plain tint.");
	}

	private static bool UnionRounded(
		nint target, (Vector2 Offset, Vector2 Size, float Radius, bool Visible, float Opacity) shape)
	{
		int left = (int)shape.Offset.X;
		int top = (int)shape.Offset.Y;
		int width = Math.Max(1, (int)shape.Size.X);
		int height = Math.Max(1, (int)shape.Size.Y);
		int radius = Math.Clamp((int)MathF.Round(shape.Radius), 0, Math.Min(width, height) / 2);
		nint part = CreateRoundRectRgn(left, top, left + width + 1, top + height + 1, radius * 2, radius * 2);
		if (part == 0)
			return false;
		bool combined = CombineRgn(target, target, part, 2) != 0;
		DeleteObject(part);
		return combined;
	}

	private static bool SetLegacyAccent(nint hwnd, bool enabled)
	{
		var policy = new AccentPolicy
		{
			State = enabled ? AccentEnableAcrylicBlurBehind : AccentDisabled,
			Flags = enabled ? 2 : 0,
			GradientColor = enabled ? LegacyAcrylicTint : 0u
		};
		int size = Marshal.SizeOf<AccentPolicy>();
		nint buffer = Marshal.AllocHGlobal(size);
		try
		{
			Marshal.StructureToPtr(policy, buffer, false);
			var data = new WindowCompositionAttributeData
			{
				Attribute = AccentPolicyAttribute,
				Data = buffer,
				Size = size
			};
			return SetWindowCompositionAttribute(hwnd, ref data) != 0;
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		if (_legacySwca)
		{
			SetWindowRgn(_hwnd, 0, true);
			SetLegacyAccent(_hwnd, enabled: false);
			return;
		}
		try
		{
			_windowTarget!.Root = null;
			_spriteVisual!.Dispose();
			_companionVisual!.Dispose();
			_clipGeometry!.Dispose();
			_companionClipGeometry!.Dispose();
			_containerVisual!.Dispose();
			_windowTarget.Dispose();
			_compositor!.Dispose();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Acrylic dispose: " + exception.Message);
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

	[DllImport("user32.dll", EntryPoint = "SetWindowCompositionAttribute")]
	private static extern int SetWindowCompositionAttribute(nint hwnd, ref WindowCompositionAttributeData data);

	[DllImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll", EntryPoint = "CreateRoundRectRgn")]
	private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

	[DllImport("gdi32.dll", EntryPoint = "CombineRgn")]
	private static extern int CombineRgn(nint destination, nint sourceA, nint sourceB, int mode);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeleteObject(nint gdiObject);

	[DllImport("user32.dll", EntryPoint = "SetWindowRgn")]
	private static extern int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}
