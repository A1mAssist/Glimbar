using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Microsoft.Win32;
using SkiaSharp;
using WinRT;
using Windows.System;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Glimbar.Platform.Graphics;

internal enum GlassBackdropShapeKind : byte
{
	RoundedRect,
	Ellipse
}

internal readonly record struct GlassBackdropShape(
	GlassBackdropShapeKind Kind, SKRect Bounds, float Radius, float Opacity)
{
	public static GlassBackdropShape RoundedRect(SKRect bounds, float radius, float opacity = 1f) =>
		new(GlassBackdropShapeKind.RoundedRect, bounds, radius, opacity);

	public static GlassBackdropShape Ellipse(SKRect bounds, float opacity = 1f) =>
		new(GlassBackdropShapeKind.Ellipse, bounds, 0f, opacity);
}

// A click-through window directly under a layered overlay. Windows draws the blurred backdrop into
// this window through a host backdrop brush, so the island no longer has to capture the screen and
// blur it in Skia. The main overlay stays on top and keeps its tint, icons and input.
internal sealed class GlassBackdropUnderlay : IDisposable
{
	private const int DwmUseHostBackdropBrush = 17;
	private const uint WindowExStyle = 0x082800A8u; // TOPMOST | TRANSPARENT | TOOLWINDOW | LAYERED | NOREDIRECTIONBITMAP | NOACTIVATE
	private const uint PopupWindowStyle = 0x80000000u;
	private const uint NoMoveNoSizeNoActivateNoOwnerZOrder = 0x0002u | 0x0001u | 0x0010u | 0x0200u;
	private const uint NoActivateNoZOrder = 0x0010u | 0x0004u;
	private const int ShowNoActivate = 4;
	private const int SwHide = 0;
	private const uint WmNcHitTest = 0x0084u;
	private const uint WmMouseActivate = 0x0021u;
	private const nint HitTransparent = -1;
	private const nint MouseActivateNoActivate = 3;
	private const string WindowClassName = "Glimbar.GlassBackdrop";
	private const int MaxSlots = 8;
	private const long PolicyRefreshMs = 1000;
	internal static readonly Color SolidBackdrop = Color.FromArgb(245, 24, 25, 29);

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

	[StructLayout(LayoutKind.Sequential)]
	private struct SystemPowerStatus
	{
		public byte AcLineStatus;
		public byte BatteryFlag;
		public byte BatteryLifePercent;
		public byte SystemStatusFlag;
		public int BatteryLifeTime;
		public int BatteryFullLifeTime;
	}

	private sealed class Shared
	{
		public required Compositor Compositor { get; init; }
		public required CompositionBrush BackdropBrush { get; init; }
		public required CompositionBrush SolidBrush { get; init; }
	}

	private sealed class Slot
	{
		public required SpriteVisual Visual { get; init; }
		public required CompositionGeometricClip Clip { get; init; }
		public required CompositionGeometry Geometry { get; init; }
		public required GlassBackdropShapeKind Kind { get; init; }
		public GlassBackdropShape Shape { get; set; }
		public bool Visible { get; set; }
	}

	private static readonly WindowProc StaticWindowProc = OnWindowMessage;
	private static nint _dispatcherQueueController;
	private static Shared? _shared;
	private static bool _classRegistered;
	private static bool _disabled;
	private static string _disabledReason = "";

	private readonly nint _handle;
	private readonly nint _ownerHandle;
	private readonly DesktopWindowTarget _windowTarget;
	private readonly ContainerVisual _root;
	private readonly List<Slot> _slots = new();
	private static long _nextPolicyCheckAtMs;
	private static volatile bool _useSystemBlur = true;
	private bool _shown;
	private bool _disposed;
	private (int X, int Y, int Width, int Height) _bounds;
	private CompositionPathSource? _pathSource;
	private CompositionOutline? _outline;
	private CompositionPathGeometry? _clipGeometry;
	private CompositionGeometricClip? _clip;
	private bool _clipApplied;
	private bool _policyUsesBackdrop = true;

	public nint Handle => _handle;
	public bool IsHealthy => !_disposed;

	public static bool IsSupported
	{
		get
		{
			if (_disabled)
				return false;
			if (Environment.GetEnvironmentVariable("GLIMBAR_NATIVE_GLASS") == "0")
				return false;
			return Environment.OSVersion.Version.Build >= 22000;
		}
	}

	public static string DisabledReason => _disabledReason;

	private GlassBackdropUnderlay(nint handle, nint ownerHandle, DesktopWindowTarget windowTarget, ContainerVisual root)
	{
		_handle = handle;
		_ownerHandle = ownerHandle;
		_windowTarget = windowTarget;
		_root = root;
	}

	public static GlassBackdropUnderlay? TryCreate(nint ownerHandle)
	{
		if (!IsSupported || ownerHandle == 0)
			return null;
		nint handle = 0;
		DesktopWindowTarget? target = null;
		try
		{
			if (!EnsureShared(out Shared? shared) || shared is null)
				return null;
			if (!RegisterWindowClass())
			{
				Disable("the backdrop window class could not be registered");
				return null;
			}
			handle = Win32NativeApi.CreateWindowEx(WindowExStyle, WindowClassName, "Glimbar glass backdrop",
				PopupWindowStyle, 0, 0, 1, 1, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);
			if (handle == 0)
			{
				Disable("the backdrop window could not be created");
				return null;
			}
			int enabled = 1;
			int hresult = Win32NativeApi.DwmSetWindowAttribute(handle, DwmUseHostBackdropBrush, ref enabled, 4);
			if (hresult != 0)
			{
				Disable($"Windows refused the host backdrop brush (0x{hresult:X8})");
				Win32NativeApi.DestroyWindow(handle);
				return null;
			}
			nint targetPointer = CastExtensions.As<ICompositorDesktopInterop>(shared.Compositor)
				.CreateDesktopWindowTarget(handle, isTopmost: true);
			if (targetPointer == 0)
			{
				Disable("the composition target for the backdrop could not be created");
				Win32NativeApi.DestroyWindow(handle);
				return null;
			}
			try
			{
				target = MarshalInterface<DesktopWindowTarget>.FromAbi(targetPointer);
			}
			finally
			{
				Marshal.Release(targetPointer);
			}
			ContainerVisual root = shared.Compositor.CreateContainerVisual();
			target.Root = root;
			return new GlassBackdropUnderlay(handle, ownerHandle, target, root);
		}
		catch (Exception error)
		{
			PlatformLog.Log("Glass backdrop: " + error.Message);
			target?.Dispose();
			if (handle != 0)
				Win32NativeApi.DestroyWindow(handle);
			Disable(error.Message);
			return null;
		}
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		if (_disposed)
			return;
		width = Math.Max(1, width);
		height = Math.Max(1, height);
		if (_bounds != (x, y, width, height) &&
			Win32NativeApi.SetWindowPos(_handle, 0, x, y, width, height, NoActivateNoZOrder))
			_bounds = (x, y, width, height);
	}

	public void UpdateShapes(ReadOnlySpan<GlassBackdropShape> shapes, SKPath? outline = null)
	{
		if (_disposed)
			return;
		RefreshPolicy();
		if (!UpdateClip(outline))
		{
			SetShown(false);
			return;
		}
		int count = Math.Min(shapes.Length, MaxSlots);
		bool anyVisible = false;
		for (int index = 0; index < count; index++)
		{
			GlassBackdropShape shape = shapes[index];
			if (!IsDrawable(shape))
			{
				if (index < _slots.Count)
					HideSlot(_slots[index]);
				continue;
			}
			anyVisible = true;
			UpdateSlot(index, shape);
		}
		for (int index = count; index < _slots.Count; index++)
			HideSlot(_slots[index]);
		SetShown(anyVisible);
	}

	public void Hide()
	{
		if (_disposed)
			return;
		SetShown(false);
	}

	public void SyncCaptureExclusion(nint sourceHandle)
	{
		if (_disposed || sourceHandle == 0)
			return;
		if (Win32NativeApi.GetWindowDisplayAffinity(sourceHandle, out uint affinity))
			Win32NativeApi.SetWindowDisplayAffinity(_handle, affinity);
	}

	public void PlaceBelowOwner()
	{
		if (_disposed || !_shown || _ownerHandle == 0)
			return;
		nint next = Win32NativeApi.GetWindow(_ownerHandle, 2u);
		for (int step = 0; step < 8 && next != 0 && next != _handle; step++)
		{
			if (Win32NativeApi.IsWindowVisible(next))
				break;
			next = Win32NativeApi.GetWindow(next, 2u);
		}
		if (next == _handle)
			return;
		Win32NativeApi.SetWindowPos(_handle, _ownerHandle, 0, 0, 0, 0, NoMoveNoSizeNoActivateNoOwnerZOrder);
	}

	public static void Disable(string reason)
	{
		_disabled = true;
		_disabledReason = reason;
		PlatformLog.Log("Glass backdrop: " + reason + "; the glass themes keep their captured fallback.");
	}

	private static bool IsDrawable(GlassBackdropShape shape)
	{
		return shape.Bounds.Width >= 1f && shape.Bounds.Height >= 1f && shape.Opacity > 0.001f &&
			float.IsFinite(shape.Bounds.Width) && float.IsFinite(shape.Bounds.Height) &&
			float.IsFinite(shape.Radius) && float.IsFinite(shape.Opacity);
	}

	private bool UpdateClip(SKPath? outline)
	{
		if (outline is null || outline.IsEmpty)
		{
			ClearClip();
			return outline is null;
		}
		try
		{
			_outline ??= new CompositionOutline();
			if (!_outline.Update(outline) && _clipApplied)
				return true;
			_pathSource ??= new CompositionPathSource();
			_clipGeometry ??= _root.Compositor.CreatePathGeometry();
			if (!_outline.TryApply(_pathSource, _clipGeometry))
			{
				// Reject this frame, not the native backdrop for every other window.
				ClearClip();
				return false;
			}
			if (!_clipApplied)
			{
				_clip = _root.Compositor.CreateGeometricClip(_clipGeometry);
				_root.Clip = _clip;
				_clipApplied = true;
			}
			return true;
		}
		catch (Exception error)
		{
			ClearClip();
			Disable("the glass outline could not be clipped: " + error.Message);
			return false;
		}
	}

	private void ClearClip()
	{
		if (!_clipApplied && _clip is null && _clipGeometry is null)
			return;
		_root.Clip = null;
		_clipApplied = false;
		_clip?.Dispose();
		_clip = null;
		_clipGeometry?.Dispose();
		_clipGeometry = null;
	}

	private void SetShown(bool shown)
	{
		if (!shown)
		{
			if (_shown)
			{
				_shown = false;
				Win32NativeApi.ShowWindow(_handle, SwHide);
			}
			return;
		}
		if (!_shown)
		{
			_shown = true;
			Win32NativeApi.ShowWindow(_handle, ShowNoActivate);
			PlaceBelowOwner();
		}
	}

	private void HideSlot(Slot slot)
	{
		if (!slot.Visible)
			return;
		slot.Visible = false;
		slot.Visual.IsVisible = false;
	}

	private void UpdateSlot(int index, GlassBackdropShape shape)
	{
		Slot slot = index < _slots.Count ? _slots[index] : CreateSlot(shape.Kind);
		if (slot.Kind != shape.Kind)
		{
			RemoveSlot(index);
			slot = CreateSlot(shape.Kind);
		}
		SKRect bounds = shape.Bounds;
		float width = MathF.Max(1f, bounds.Width);
		float height = MathF.Max(1f, bounds.Height);
		Vector2 size = new(width, height);
		if (!slot.Visible || slot.Shape.Kind != shape.Kind || slot.Shape.Bounds != bounds || slot.Shape.Radius != shape.Radius || slot.Shape.Opacity != shape.Opacity)
		{
			slot.Shape = shape;
			slot.Visible = true;
			slot.Visual.Offset = new Vector3(bounds.Left, bounds.Top, 0f);
			slot.Visual.Size = size;
			slot.Visual.Opacity = Math.Clamp(shape.Opacity, 0f, 1f);
			if (slot.Kind == GlassBackdropShapeKind.Ellipse)
			{
				var ellipse = (CompositionEllipseGeometry)slot.Geometry;
				ellipse.Center = new Vector2(width / 2f, height / 2f);
				ellipse.Radius = new Vector2(width / 2f, height / 2f);
			}
			else
			{
				var rounded = (CompositionRoundedRectangleGeometry)slot.Geometry;
				rounded.Size = size;
				float radius = Math.Clamp(shape.Radius, 0f, MathF.Min(width, height) / 2f);
				rounded.CornerRadius = new Vector2(radius, radius);
			}
			slot.Visual.IsVisible = true;
		}
	}

	private Slot CreateSlot(GlassBackdropShapeKind kind)
	{
		Shared shared = _shared!;
		CompositionGeometry geometry = kind == GlassBackdropShapeKind.Ellipse
			? shared.Compositor.CreateEllipseGeometry()
			: shared.Compositor.CreateRoundedRectangleGeometry();
		CompositionGeometricClip clip = shared.Compositor.CreateGeometricClip(geometry);
		SpriteVisual visual = shared.Compositor.CreateSpriteVisual();
		visual.Clip = clip;
		visual.IsVisible = false;
		visual.Brush = _policyUsesBackdrop ? shared.BackdropBrush : shared.SolidBrush;
		_root.Children.InsertAtTop(visual);
		var slot = new Slot { Visual = visual, Clip = clip, Geometry = geometry, Kind = kind };
		_slots.Add(slot);
		return slot;
	}

	private void RemoveSlot(int index)
	{
		Slot slot = _slots[index];
		try
		{
			_root.Children.Remove(slot.Visual);
		}
		catch
		{
			// The composition target may already be gone during shutdown.
		}
		slot.Visual.Dispose();
		slot.Clip.Dispose();
		slot.Geometry.Dispose();
		_slots.RemoveAt(index);
	}

	private void RefreshPolicy()
	{
		// A different window may have observed the change. Each applies it to its own visuals.
		bool useBlur = UseSystemBlur();
		if (_policyUsesBackdrop == useBlur) return;
		Shared shared = _shared!;
		CompositionBrush brush = useBlur ? shared.BackdropBrush : shared.SolidBrush;
		foreach (Slot slot in _slots)
			slot.Visual.Brush = brush;
		_policyUsesBackdrop = useBlur;
	}

	internal static bool UseSystemBlur()
	{
		long now = Environment.TickCount64;
		long next = Volatile.Read(ref _nextPolicyCheckAtMs);
		if (now >= next && Interlocked.CompareExchange(ref _nextPolicyCheckAtMs, now + PolicyRefreshMs, next) == next)
		{
			bool useBlur = WindowsDrawsBlur();
			if (_useSystemBlur != useBlur)
			{
				_useSystemBlur = useBlur;
				PlatformLog.Log(useBlur
					? "Glass backdrop: live blur on"
					: "Glass backdrop: transparency is off or battery saver is on, showing a solid surface");
			}
		}
		return _useSystemBlur;
	}

	private static bool WindowsDrawsBlur()
	{
		bool transparency = true;
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
				@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
			if (key?.GetValue("EnableTransparency") is int value)
				transparency = value != 0;
		}
		catch
		{
			// The default when the value cannot be read is on.
		}
		bool energySaver = false;
		try
		{
			if (GetSystemPowerStatus(out SystemPowerStatus status))
				energySaver = status.SystemStatusFlag == 1;
		}
		catch
		{
			// Battery saver is an optional refinement.
		}
		return transparency && !energySaver;
	}

	private static bool EnsureShared(out Shared? shared)
	{
		if (_shared is not null)
		{
			shared = _shared;
			return true;
		}
		try
		{
			EnsureDispatcherQueue();
			var compositor = new Compositor();
			CompositionBrush backdrop = compositor.CreateHostBackdropBrush();
			CompositionBrush solid = compositor.CreateColorBrush(SolidBackdrop);
			_shared = new Shared
			{
				Compositor = compositor,
				BackdropBrush = backdrop,
				SolidBrush = solid
			};
			shared = _shared;
			return true;
		}
		catch (Exception error)
		{
			Disable("the compositor could not start: " + error.Message);
			shared = null;
			return false;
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

	private static bool RegisterWindowClass()
	{
		if (_classRegistered)
			return true;
		var windowClass = new WindowClassEx
		{
			Size = (uint)Marshal.SizeOf<WindowClassEx>(),
			WindowProc = Marshal.GetFunctionPointerForDelegate(StaticWindowProc),
			Instance = Win32NativeApi.GetModuleHandle(null),
			ClassName = WindowClassName
		};
		if (Win32NativeApi.RegisterClassEx(ref windowClass) == 0 && Marshal.GetLastWin32Error() != 1410)
			return false;
		_classRegistered = true;
		return true;
	}

	private static nint OnWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		return message switch
		{
			WmNcHitTest => HitTransparent,
			WmMouseActivate => MouseActivateNoActivate,
			_ => Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam)
		};
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_shown = false;
		try
		{
			for (int index = _slots.Count - 1; index >= 0; index--)
				RemoveSlot(index);
			ClearClip();
			_windowTarget.Root = null;
			_windowTarget.Dispose();
			_root.Dispose();
		}
		catch (Exception error)
		{
			PlatformLog.Log("Glass backdrop dispose: " + error.Message);
		}
		finally
		{
			_pathSource?.Dispose();
		}
		Win32NativeApi.DestroyWindow(_handle);
	}

	[DllImport("CoreMessaging.dll", EntryPoint = "CreateDispatcherQueueController")]
	private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

}
