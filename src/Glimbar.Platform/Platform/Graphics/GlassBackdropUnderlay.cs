using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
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
	private const float RegionSampleStepPixels = 4f;
	private const int RegionMaxPoints = 4096;

	private struct DispatcherQueueOptions
	{
		public int Size;
		public int ThreadType;
		public int ApartmentType;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct NativePoint
	{
		public int X;
		public int Y;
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
		public bool UseBlur { get; set; }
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
	private readonly long _createdAtMs;
	private long _nextPolicyCheckAtMs;
	private bool _shown;
	private bool _disposed;
	private bool _regionApplied;
	private int _regionHash;
	private int _regionPointCount;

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
		_createdAtMs = Environment.TickCount64;
		_nextPolicyCheckAtMs = _createdAtMs;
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
		Win32NativeApi.SetWindowPos(_handle, 0, x, y, Math.Max(1, width), Math.Max(1, height), NoActivateNoZOrder);
	}

	public void UpdateShapes(ReadOnlySpan<GlassBackdropShape> shapes, SKPath? outline = null)
	{
		if (_disposed)
			return;
		if (!UpdateRegion(outline))
		{
			SetShown(false);
			return;
		}
		RefreshPolicy();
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
		if (shape.Bounds.Width < 1f || shape.Bounds.Height < 1f || float.IsNaN(shape.Bounds.Width) || float.IsNaN(shape.Bounds.Height))
			return false;
		return shape.Opacity > 0.001f;
	}

	private static float Distance(SKPoint a, SKPoint b)
	{
		float dx = a.X - b.X, dy = a.Y - b.Y;
		return MathF.Sqrt(dx * dx + dy * dy);
	}

	private bool UpdateRegion(SKPath? outline)
	{
		if (outline is null || outline.IsEmpty)
		{
			ClearRegion();
			return true;
		}
		SKPoint[] points = ArrayPool<SKPoint>.Shared.Rent(RegionMaxPoints);
		int[] contourCounts = ArrayPool<int>.Shared.Rent(32);
		try
		{
			int total = 0;
			int contours = 0;
			int contourStart = 0;
			bool active = false;
			bool overflow = false;
			SKPoint[] pointsBuffer = new SKPoint[4];
			void FinishContour()
			{
				int count = total - contourStart;
				if (count < 3)
				{
					total = contourStart;
					return;
				}
				if (contours >= contourCounts.Length)
				{
					overflow = true;
					return;
				}
				contourCounts[contours++] = count;
				contourStart = total;
			}
			bool AddPoint(SKPoint point)
			{
				if (total >= RegionMaxPoints)
				{
					overflow = true;
					return false;
				}
				points[total++] = point;
				return true;
			}
			void AddQuad(SKPoint a, SKPoint b, SKPoint c)
			{
				int count = Math.Clamp((int)MathF.Ceiling((Distance(a, b) + Distance(b, c)) / RegionSampleStepPixels), 2, 256);
				for (int index = 1; index <= count && !overflow; index++)
				{
					float t = index / (float)count, s = 1f - t;
					AddPoint(new SKPoint(s * s * a.X + 2f * s * t * b.X + t * t * c.X,
						s * s * a.Y + 2f * s * t * b.Y + t * t * c.Y));
				}
			}
			void AddCubic(SKPoint a, SKPoint b, SKPoint c, SKPoint d)
			{
				int count = Math.Clamp((int)MathF.Ceiling((Distance(a, b) + Distance(b, c) + Distance(c, d)) / RegionSampleStepPixels), 2, 256);
				for (int index = 1; index <= count && !overflow; index++)
				{
					float t = index / (float)count, s = 1f - t;
					float s2 = s * s, t2 = t * t;
					AddPoint(new SKPoint(s2 * s * a.X + 3f * s2 * t * b.X + 3f * s * t2 * c.X + t2 * t * d.X,
						s2 * s * a.Y + 3f * s2 * t * b.Y + 3f * s * t2 * c.Y + t2 * t * d.Y));
				}
			}
			void AddConic(SKPoint a, SKPoint b, SKPoint c, float weight)
			{
				int count = Math.Clamp((int)MathF.Ceiling((Distance(a, b) + Distance(b, c)) / RegionSampleStepPixels), 2, 256);
				for (int index = 1; index <= count && !overflow; index++)
				{
					float t = index / (float)count, s = 1f - t;
					float wa = s * s, wb = 2f * weight * s * t, wc = t * t, wsum = wa + wb + wc;
					AddPoint(new SKPoint((wa * a.X + wb * b.X + wc * c.X) / wsum,
						(wa * a.Y + wb * b.Y + wc * c.Y) / wsum));
				}
			}
			using SKPath.RawIterator iterator = outline.CreateRawIterator();
			SKPathVerb verb;
			while (!overflow && (verb = iterator.Next(pointsBuffer)) != SKPathVerb.Done)
			{
				switch (verb)
				{
					case SKPathVerb.Move:
						if (active)
							FinishContour();
						contourStart = total;
						AddPoint(pointsBuffer[0]);
						active = true;
						break;
					case SKPathVerb.Line:
						if (!active)
						{
							contourStart = total;
							AddPoint(pointsBuffer[0]);
							active = true;
						}
						AddPoint(pointsBuffer[1]);
						break;
					case SKPathVerb.Quad:
						AddQuad(pointsBuffer[0], pointsBuffer[1], pointsBuffer[2]);
						break;
					case SKPathVerb.Conic:
						AddConic(pointsBuffer[0], pointsBuffer[1], pointsBuffer[2], iterator.ConicWeight());
						break;
					case SKPathVerb.Cubic:
						AddCubic(pointsBuffer[0], pointsBuffer[1], pointsBuffer[2], pointsBuffer[3]);
						break;
					case SKPathVerb.Close:
						if (active)
						{
							FinishContour();
							active = false;
						}
						break;
				}
			}
			if (overflow)
			{
				Disable("the glass outline has too many points to clip");
				return false;
			}
			if (active)
				FinishContour();
			if (overflow)
			{
				Disable("the glass outline has too many points to clip");
				return false;
			}
			if (contours == 0)
			{
				ClearRegion();
				return true;
			}
			int hash = 17;
			hash = unchecked(hash * 31 + contours);
			for (int contour = 0; contour < contours; contour++)
				hash = unchecked(hash * 31 + contourCounts[contour]);
			for (int index = 0; index < total; index++)
			{
				hash = unchecked(hash * 31 + (int)MathF.Round(points[index].X));
				hash = unchecked(hash * 31 + (int)MathF.Round(points[index].Y));
			}
			if (_regionApplied && _regionPointCount == total && _regionHash == hash)
				return true;
			nint region = CreateRectRgn(0, 0, 0, 0);
			if (region == 0)
			{
				Disable("Windows could not allocate a glass clipping region");
				return false;
			}
			int offset = 0;
			for (int contour = 0; contour < contours; contour++)
			{
				int count = contourCounts[contour];
				NativePoint[] nativePoints = ArrayPool<NativePoint>.Shared.Rent(count);
				try
				{
					for (int index = 0; index < count; index++)
					{
						SKPoint point = points[offset + index];
						nativePoints[index] = new NativePoint
						{
							X = (int)MathF.Round(point.X),
							Y = (int)MathF.Round(point.Y)
						};
					}
					nint part = CreatePolygonRgn(nativePoints, count, 2);
					if (part == 0 || CombineRgn(region, region, part, 2) == 0)
					{
						if (part != 0)
							DeleteObject(part);
						DeleteObject(region);
						Disable("Windows could not build the glass clipping region");
						return false;
					}
					DeleteObject(part);
				}
				finally
				{
					ArrayPool<NativePoint>.Shared.Return(nativePoints);
				}
				offset += count;
			}
			if (SetWindowRgn(_handle, region, true) == 0)
			{
				DeleteObject(region);
				Disable("Windows refused the glass clipping region");
				return false;
			}
			_regionApplied = true;
			_regionHash = hash;
			_regionPointCount = total;
			return true;
		}
		finally
		{
			ArrayPool<SKPoint>.Shared.Return(points);
			ArrayPool<int>.Shared.Return(contourCounts);
		}
	}

	private void ClearRegion()
	{
		if (!_regionApplied)
			return;
		SetWindowRgn(_handle, 0, true);
		_regionApplied = false;
		_regionHash = 0;
		_regionPointCount = 0;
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
		Shared shared = _shared!;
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
			slot.Visual.Brush = shared.UseBlur ? shared.BackdropBrush : shared.SolidBrush;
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
		visual.Brush = shared.UseBlur ? shared.BackdropBrush : shared.SolidBrush;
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
		long now = Environment.TickCount64;
		if (now < _nextPolicyCheckAtMs)
			return;
		_nextPolicyCheckAtMs = now + PolicyRefreshMs;
		Shared shared = _shared!;
		bool useBlur = WindowsDrawsBlur();
		if (shared.UseBlur == useBlur)
			return;
		shared.UseBlur = useBlur;
		CompositionBrush brush = useBlur ? shared.BackdropBrush : shared.SolidBrush;
		foreach (Slot slot in _slots)
			slot.Visual.Brush = brush;
		PlatformLog.Log(useBlur
			? "Glass backdrop: live blur on"
			: "Glass backdrop: Windows transparency or battery saver is off, showing a solid surface");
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
			CompositionBrush solid = compositor.CreateColorBrush(Color.FromArgb(245, 24, 25, 29));
			_shared = new Shared
			{
				Compositor = compositor,
				BackdropBrush = backdrop,
				SolidBrush = solid,
				UseBlur = WindowsDrawsBlur()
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
		for (int index = _slots.Count - 1; index >= 0; index--)
			RemoveSlot(index);
		try
		{
			_windowTarget.Root = null;
			_windowTarget.Dispose();
			_root.Dispose();
		}
		catch (Exception error)
		{
			PlatformLog.Log("Glass backdrop dispose: " + error.Message);
		}
		Win32NativeApi.DestroyWindow(_handle);
	}

	[DllImport("CoreMessaging.dll", EntryPoint = "CreateDispatcherQueueController")]
	private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

	[DllImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll", EntryPoint = "CreatePolygonRgn")]
	private static extern nint CreatePolygonRgn(NativePoint[] points, int count, int mode);

	[DllImport("gdi32.dll", EntryPoint = "CombineRgn")]
	private static extern int CombineRgn(nint destination, nint sourceA, nint sourceB, int mode);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeleteObject(nint gdiObject);

	[DllImport("user32.dll", EntryPoint = "SetWindowRgn")]
	private static extern int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}
