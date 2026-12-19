using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private SKImage? _staticFrame;
	private nint _staticFrameContext;
	private float _staticDpiScale;
	private float _staticLayoutWidth;
	private float _staticLayoutHeight;
	private float _staticBarWidth;
	private int _staticLeft;
	private int _staticTop;
	private int _staticWidth;
	private int _staticHeight;
	private TaskbarArrangement? _staticLayout;
	private string _staticThemeName = "";
	private SKColor _staticPill;
	private bool _staticGlass;
	private SKColor _staticAccent;
	private SKColor? _staticThemeEdge;
	private IslandSide _staticEdge;
	private bool _staticIslandStyle;
	private IReadOnlyList<TaskbarApp>? _staticApps;
	private IReadOnlyDictionary<string, SKImage>? _staticAppIcons;
	private IReadOnlyList<TrayIconState>? _staticTray;
	private TrayIconState[] _staticTrayVisual = [];
	private QuickStatus _staticQuick;
	private TaskbarExtras? _staticExtras;
	private Func<string, bool>? _staticIconLoading;
	private Func<nint, SKImage?>? _staticBadgeOf;
	private IReadOnlyDictionary<string, SKImage>? _staticLargeIcons;
	private Func<string, AppBadge>? _staticAppBadgeOf;
	private LanguageTag.LanguageTagValue? _staticInput;
	private int _staticToasts;
	private bool _staticFresh;
	private bool _staticQuiet;
	private bool _staticShowClockSeconds;
	private bool[] _staticLoading = [];
	private bool[] _staticFlashing = [];
	private SKImage?[] _staticWindowBadges = [];
	private AppBadge[] _staticAppBadges = [];

	private bool CanUseStaticFrame(SKCanvas canvas, float dpiScale, TaskbarPointer pointer)
	{
    if (IsVertical || SlotAnimation is not null || TrayChevronAnimating || _trayChevronOpen || VolumeGlyphAnimating || pointer.Hover >= 0 || pointer.Pressed >= 0 ||
			pointer.Dragged >= 0 || pointer.Moved is not null || pointer.Swell is not null || pointer.DraggedTrayKey is not null || pointer.TrayHideTarget || pointer.TrayInsertX.HasValue ||
			pointer.Label is { Length: > 0 } || Theme.Pill.Alpha != byte.MaxValue || Theme.Glass || Theme.Chroma is not null)
		{
			return false;
		}
		GRRecordingContext? context = canvas.Context;
		if (context is null || context.IsAbandoned)
		{
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		return matrix.Persp0 == 0f && matrix.Persp1 == 0f && matrix.Persp2 == 1f &&
			matrix.SkewX == 0f && matrix.SkewY == 0f &&
			MathF.Abs(matrix.ScaleX - dpiScale) < 0.001f && MathF.Abs(matrix.ScaleY - dpiScale) < 0.001f &&
			MathF.Abs(matrix.TransX - MathF.Round(matrix.TransX)) < 0.001f &&
			MathF.Abs(matrix.TransY - MathF.Round(matrix.TransY)) < 0.001f;
	}

	private bool MatchesStaticFrame(GRRecordingContext context, float dpiScale, TaskbarScene scene,
		TaskbarArrangement layout, float layoutWidth, float layoutHeight, float barWidth, int left, int top, int width, int height)
	{
		if (_staticFrame is null || _staticFrameContext != context.Handle || !_staticFrame.IsValid(context) ||
			_staticDpiScale != dpiScale || _staticLayoutWidth != layoutWidth || _staticLayoutHeight != layoutHeight ||
			_staticBarWidth != barWidth || _staticLeft != left || _staticTop != top || _staticWidth != width ||
			_staticHeight != height || !ReferenceEquals(_staticLayout, layout) ||
			_staticThemeName != Theme.Name || _staticPill != Theme.Pill || _staticGlass != Theme.Glass ||
			_staticAccent != Theme.Accent || _staticThemeEdge != Theme.Edge || _staticEdge != Edge ||
			_staticIslandStyle != IsIslandStyle || !ReferenceEquals(_staticApps, scene.Apps) ||
			!ReferenceEquals(_staticAppIcons, scene.AppIcons) || _staticQuick != scene.Quick ||
			_staticExtras != scene.Extras || !ReferenceEquals(_staticLargeIcons, scene.LargeIcons) ||
			_staticInput != scene.Input || _staticToasts != ToastCount || _staticFresh != FreshToast || _staticQuiet != scene.Quiet || _staticShowClockSeconds != scene.ShowClockSeconds)
		{
			return false;
		}
		if (!ReferenceEquals(_staticTray, scene.Tray) && !SameVisibleTray(scene.Tray))
		{
			return false;
		}
		if ((!ReferenceEquals(_staticIconLoading, scene.IconLoading) || !ReferenceEquals(_staticBadgeOf, scene.BadgeOf) ||
			!ReferenceEquals(_staticAppBadgeOf, scene.AppBadgeOf) || _staticLoading.Length != scene.Apps.Count ||
			_staticFlashing.Length != scene.Apps.Count ||
			_staticWindowBadges.Length != scene.Apps.Count || _staticAppBadges.Length != scene.Apps.Count) &&
			!SameRenderedAppState(scene))
		{
			return false;
		}
		return true;
	}

	private bool SameVisibleTray(IReadOnlyList<TrayIconState> tray)
	{
		if (_staticTrayVisual.Length != tray.Count)
		{
			return false;
		}
		for (int index = 0; index < tray.Count; index++)
		{
			TrayIconState current = tray[index];
			TrayIconState cached = _staticTrayVisual[index];
			if (current.Shown != cached.Shown || !string.Equals(current.Id, cached.Id, StringComparison.Ordinal) ||
				!ReferenceEquals(current.Icon, cached.Icon))
			{
				return false;
			}
		}
		return true;
	}

	private bool SameRenderedAppState(TaskbarScene scene)
	{
		if (_staticLoading.Length != scene.Apps.Count || _staticFlashing.Length != scene.Apps.Count ||
			_staticWindowBadges.Length != scene.Apps.Count ||
			_staticAppBadges.Length != scene.Apps.Count)
		{
			return false;
		}
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			TaskbarApp app = scene.Apps[index];
			if (_staticLoading[index] != scene.IconLoading(app.AppKey) ||
				_staticFlashing[index] != app.IsFlashing ||
				!ReferenceEquals(_staticWindowBadges[index], GetPreferredWindowBadge(app, scene)) ||
				_staticAppBadges[index] != (scene.AppBadgeOf?.Invoke(app.AppKey) ?? AppBadge.Empty))
			{
				return false;
			}
		}
		return true;
	}

	private static SKImage? GetPreferredWindowBadge(TaskbarApp app, TaskbarScene scene)
	{
		if (!app.IsRunning || scene.BadgeOf is not { } getWindowBadge)
		{
			return null;
		}
		nint? window = TrayAppResolver.FindPreferredWindowHandle(app.Windows, getWindowBadge,
			static (get, handle) => get(handle) != null);
		return window is nint handle ? getWindowBadge(handle) : null;
	}

	private void RememberRenderedAppState(TaskbarScene scene)
	{
		int count = scene.Apps.Count;
		bool[] loading = new bool[count];
		bool[] flashing = new bool[count];
		SKImage?[] windowBadges = new SKImage?[count];
		AppBadge[] appBadges = new AppBadge[count];
		for (int index = 0; index < count; index++)
		{
			TaskbarApp app = scene.Apps[index];
			loading[index] = scene.IconLoading(app.AppKey);
			flashing[index] = app.IsFlashing;
			windowBadges[index] = GetPreferredWindowBadge(app, scene);
			appBadges[index] = scene.AppBadgeOf?.Invoke(app.AppKey) ?? AppBadge.Empty;
		}
		_staticLoading = loading;
		_staticFlashing = flashing;
		_staticWindowBadges = windowBadges;
		_staticAppBadges = appBadges;
	}

	private void RememberVisibleTray(IReadOnlyList<TrayIconState> tray)
	{
		TrayIconState[] visual = new TrayIconState[tray.Count];
		for (int index = 0; index < tray.Count; index++)
		{
			visual[index] = tray[index];
		}
		_staticTrayVisual = visual;
	}

	private void RememberMatchingAliases(TaskbarScene scene)
	{
		_staticTray = scene.Tray;
		_staticIconLoading = scene.IconLoading;
		_staticBadgeOf = scene.BadgeOf;
		_staticAppBadgeOf = scene.AppBadgeOf;
	}

	private void RememberStaticFrameInputs(GRRecordingContext context, float dpiScale, TaskbarScene scene,
		TaskbarArrangement layout, float layoutWidth, float layoutHeight, float barWidth, int left, int top, int width, int height)
	{
		_staticFrameContext = context.Handle;
		_staticDpiScale = dpiScale;
		_staticLayoutWidth = layoutWidth;
		_staticLayoutHeight = layoutHeight;
		_staticBarWidth = barWidth;
		_staticLeft = left;
		_staticTop = top;
		_staticWidth = width;
		_staticHeight = height;
		_staticLayout = layout;
		_staticThemeName = Theme.Name;
		_staticPill = Theme.Pill;
		_staticGlass = Theme.Glass;
		_staticAccent = Theme.Accent;
		_staticThemeEdge = Theme.Edge;
		_staticEdge = Edge;
		_staticIslandStyle = IsIslandStyle;
		_staticApps = scene.Apps;
		_staticAppIcons = scene.AppIcons;
		_staticTray = scene.Tray;
		_staticQuick = scene.Quick;
		_staticExtras = scene.Extras;
		_staticIconLoading = scene.IconLoading;
		_staticBadgeOf = scene.BadgeOf;
		_staticLargeIcons = scene.LargeIcons;
		_staticAppBadgeOf = scene.AppBadgeOf;
		_staticInput = scene.Input;
		_staticToasts = ToastCount; _staticFresh = FreshToast;
		_staticQuiet = scene.Quiet;
		_staticShowClockSeconds = scene.ShowClockSeconds;
		RememberVisibleTray(scene.Tray);
		RememberRenderedAppState(scene);
	}

	private bool TryDrawStaticFrame(SKCanvas canvas, float dpiScale, float layoutWidth, float layoutHeight,
		float barWidth, TaskbarScene scene, TaskbarArrangement layout, TaskbarPointer pointer, SKRect bar,
		SKRect raisedBar, float slotsLeft, SKPath outline)
	{
		if (!CanUseStaticFrame(canvas, dpiScale, pointer))
		{
			return false;
		}
		GRRecordingContext context = canvas.Context!;
		int left = (int)MathF.Floor((bar.Left - FlareRadius - 2f) * dpiScale);
		int top = (int)MathF.Floor((bar.Top - 2f) * dpiScale);
		int right = (int)MathF.Ceiling((bar.Right + FlareRadius + 2f) * dpiScale);
		int bottom = (int)MathF.Ceiling((bar.Bottom + 2f) * dpiScale);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 8192 || height > 2048)
		{
			return false;
		}

		if (!MatchesStaticFrame(context, dpiScale, scene, layout, layoutWidth, layoutHeight, barWidth, left, top, width, height))
		{
			DisposeStaticFrame();
			SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var properties = new SKSurfaceProperties(DisplayPixelGeometry.Current);
			using SKSurface? surface = SKSurface.Create(context, budgeted: true, info, properties);
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Scale(dpiScale);
			DrawBackdrop(target, outline, raisedBar, bar);
			DrawOutline(target, outline, raisedBar, dpiScale);
			using (new CanvasState(target))
			{
				target.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
				DrawSlots(target, scene, layout, pointer, bar, slotsLeft, swell: null, skipClock: true);
			}
			_staticFrame = surface.Snapshot();
			if (_staticFrame == null)
			{
				return false;
			}
			RememberStaticFrameInputs(context, dpiScale, scene, layout, layoutWidth, layoutHeight, barWidth, left, top, width, height);
		}
		else
		{
			RememberMatchingAliases(scene);
		}

		canvas.DrawImage(_staticFrame, new SKRect(left / dpiScale, top / dpiScale, right / dpiScale, bottom / dpiScale),
			new SKSamplingOptions(SKFilterMode.Nearest));
		using (new CanvasState(canvas))
		{
			canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
			DrawClockSlot(canvas, scene, layout, bar, slotsLeft);
		}
		return true;
	}

	private void DrawClockSlot(SKCanvas canvas, TaskbarScene scene, TaskbarArrangement layout, SKRect bar, float slotsLeft)
	{
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			PlacedSlot placed = layout.Slots[index];
			if (placed.Slot.Kind != TaskbarSlotKind.Clock)
			{
				continue;
			}
			float left = slotsLeft + placed.X;
			var bounds = new SKRect(left, bar.Top, left + placed.Slot.Width, bar.Bottom);
			DrawClock(canvas, bounds, scene.Now, scene.ShowClockSeconds);
			return;
		}
	}

	private void DisposeStaticFrame()
	{
		_staticFrame?.Dispose();
		_staticFrame = null;
		_staticFrameContext = 0;
		_staticLayout = null;
	}
}
