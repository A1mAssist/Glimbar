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
	private SKImage? _staticBackdrop;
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
	private bool _staticNativeGlass;
	private SKColor _staticAccent;
	private SKColor? _staticThemeEdge;
	private IslandSide _staticEdge;
	private bool _staticIslandStyle;
	private bool _staticLightSurface;
	private IReadOnlyList<TaskbarApp>? _staticApps;
	private IReadOnlyDictionary<string, TaskbarAppAudio>? _staticAppAudio;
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
	private bool[] _liveSlots = [];
	private (string Time, string Date)? _attentionClock;
	private SKImage?[] _staticWindowBadges = [];
	private AppBadge[] _staticAppBadges = [];

	private bool CanUseStaticFrame(SKCanvas canvas, float dpiScale, TaskbarPointer pointer)
	{
		var conditions = new TaskbarFrameCacheConditions(
			IsVertical, SlotAnimation is not null, TrayChevronAnimating, _trayChevronOpen, VolumeGlyphAnimating,
			pointer.Hover, pointer.Pressed, pointer.Label is { Length: > 0 }, pointer.Dragged, pointer.Moved is not null,
			pointer.DraggedTraySlot, pointer.DraggedTrayKey is not null, pointer.TrayHideTarget,
			pointer.TrayInsertX.HasValue, pointer.PullsOff, pointer.Swell is not null,
			Theme.Pill.Alpha == byte.MaxValue, Theme.Glass, Theme.Chroma is not null);
		if (!TaskbarFrameCachePolicy.AllowsStaticFrame(conditions))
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
		if (_staticFrame is null || _staticFrameContext != context.Handle ||
			!_staticFrame.IsValid(context) || _staticBackdrop?.IsValid(context) == false ||
			_staticDpiScale != dpiScale || _staticLayoutWidth != layoutWidth || _staticLayoutHeight != layoutHeight ||
			_staticBarWidth != barWidth || _staticLeft != left || _staticTop != top || _staticWidth != width ||
			_staticHeight != height || !ReferenceEquals(_staticLayout, layout) ||
			_staticThemeName != Theme.Name || _staticPill != Theme.Pill || _staticGlass != Theme.Glass || _staticNativeGlass != NativeGlassBackdrop ||
			_staticAccent != Theme.Accent || _staticThemeEdge != Theme.Edge || _staticEdge != Edge ||
			_staticIslandStyle != IsIslandStyle || _staticLightSurface != _lightSurface ||
			!ReferenceEquals(_staticApps, scene.Apps) ||
			!ReferenceEquals(_staticAppAudio, scene.AppAudio) ||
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
		_staticNativeGlass = NativeGlassBackdrop;
		_staticAccent = Theme.Accent;
		_staticThemeEdge = Theme.Edge;
		_staticEdge = Edge;
		_staticIslandStyle = IsIslandStyle;
		_staticLightSurface = _lightSurface;
		_staticApps = scene.Apps;
		_staticAppAudio = scene.AppAudio;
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

	internal bool UpdateAttentionSlots(TaskbarScene scene, TaskbarArrangement layout, Span<bool> live)
	{
		// The glow paints over earlier slots, but under the next slot and any wide badges to its right.
		bool previous = false, any = false, changed = false;
		for (int i = 0; i < layout.Slots.Count; i++)
		{
			TaskbarSlot slot = layout.Slots[i].Slot;
			bool flashing = false, redraw = previous;
			if (slot.Kind == TaskbarSlotKind.App)
			{
				TaskbarApp app = scene.Apps[slot.Index];
				flashing = app.IsFlashing || IsAttentionApp(app);
				redraw = flashing || previous || (any && GetPreferredWindowBadge(app, scene) is { } badge && badge.Width > 2 * badge.Height);
			}
			changed |= live[i] != redraw;
			live[i] = redraw;
			previous = flashing;
			any |= flashing;
		}
		return changed;
	}

	private bool TryDrawStaticFrame(SKCanvas canvas, float dpiScale, float layoutWidth, float layoutHeight,
		float barWidth, TaskbarScene scene, TaskbarArrangement layout, TaskbarPointer pointer, SKRect bar,
		SKRect raisedBar, float slotsLeft, SKPath outline, bool attentionAnimating)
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
		int canvasWidth = (int)MathF.Round(layoutWidth * dpiScale);
		int canvasHeight = (int)MathF.Round(layoutHeight * dpiScale);
		if (attentionAnimating)
		{
			// Preserve the live outline's raster origin and bottom clip at fractional DPI.
			if (canvas.TotalMatrix.TransX != 0 || canvas.TotalMatrix.TransY != 0 || canvasWidth > 8192 || canvasHeight > 2048) return false;
			left = Math.Max(0, left);
			top = Math.Max(0, top);
			right = Math.Min(right, canvasWidth);
			bottom = Math.Min(bottom, canvasHeight);
		}
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 8192 || height > 2048)
		{
			return false;
		}

		if (attentionAnimating && _liveSlots.Length != layout.Slots.Count) _liveSlots = new bool[layout.Slots.Count];
		(string Time, string Date)? clock = attentionAnimating ? GetClockText(scene.Now, scene.ShowClockSeconds) : null;
		if ((attentionAnimating && UpdateAttentionSlots(scene, layout, _liveSlots)) || clock != _attentionClock ||
			!MatchesStaticFrame(context, dpiScale, scene, layout, layoutWidth, layoutHeight, barWidth, left, top, width, height))
		{
			DisposeStaticFrame();
			_attentionClock = clock;
			SKImageInfo info = new(attentionAnimating ? canvasWidth : width, attentionAnimating ? canvasHeight : height,
				SKColorType.Bgra8888, SKAlphaType.Premul);
			using var properties = new SKSurfaceProperties(DisplayPixelGeometry.Current);
			using SKSurface? surface = SKSurface.Create(context, budgeted: true, info, properties);
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			if (!attentionAnimating) target.Translate(-left, -top);
			target.Scale(dpiScale);
			DrawBackdrop(target, outline, raisedBar, bar);
			DrawOutline(target, outline, raisedBar, dpiScale);
			if (!attentionAnimating)
			{
				_staticBackdrop = surface.Snapshot();
				if (_staticBackdrop is null) return false;
			}
			using (new CanvasState(target))
			{
				target.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
				DrawSlots(target, scene, layout, TaskbarPointer.None, bar, slotsLeft, swell: null, cacheStatic: true);
			}
			_staticFrame = attentionAnimating ? surface.Snapshot(new SKRectI(left, top, right, bottom)) : surface.Snapshot();
			if (_staticFrame == null)
			{
				_staticBackdrop?.Dispose();
				_staticBackdrop = null;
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
			int hover = pointer.Hover;
			bool highlight = pointer.Dragged < 0 && hover >= 0 && hover < layout.Slots.Count &&
				pointer.Moved is null && !pointer.TrayHideTarget;
			if (highlight && layout.Slots[hover].Slot.Kind == TaskbarSlotKind.Clock)
			{
				DrawSlotHighlight(canvas, GetStaticSlotBounds(layout, hover, bar, slotsLeft), hover == pointer.Pressed);
			}
			else if (highlight)
			{
				DrawStaticHoverSlot(canvas, scene, layout, pointer, bar, slotsLeft, hover, dpiScale, left, top);
			}
			if (attentionAnimating)
			{
				for (int i = 0; i < _liveSlots.Length; i++)
					if (_liveSlots[i]) DrawSlot(canvas, layout.Slots[i].Slot, GetStaticSlotBounds(layout, i, bar, slotsLeft), scene, 1f);
			}
			else DrawClockSlot(canvas, scene, layout, bar, slotsLeft);
		}
		return true;
	}

	private static SKRect GetStaticSlotBounds(TaskbarArrangement layout, int index, SKRect bar, float slotsLeft)
	{
		PlacedSlot placed = layout.Slots[index];
		float left = slotsLeft + placed.X;
		return new SKRect(left, bar.Top, left + placed.Slot.Width, bar.Bottom);
	}

	private void DrawStaticHoverSlot(SKCanvas canvas, TaskbarScene scene, TaskbarArrangement layout, TaskbarPointer pointer,
		SKRect bar, float slotsLeft, int hover, float dpiScale, int frameLeft, int frameTop)
	{
		SKRect bounds = GetStaticSlotBounds(layout, hover, bar, slotsLeft);
		if (_staticBackdrop is { } backdrop)
		{
			var source = new SKRect(
				MathF.Floor(bounds.Left * dpiScale) - frameLeft,
				MathF.Floor(bounds.Top * dpiScale) - frameTop,
				MathF.Ceiling(bounds.Right * dpiScale) - frameLeft,
				MathF.Ceiling(bounds.Bottom * dpiScale) - frameTop);
			source.Left = Math.Clamp(source.Left, 0f, backdrop.Width);
			source.Top = Math.Clamp(source.Top, 0f, backdrop.Height);
			source.Right = Math.Clamp(source.Right, source.Left, backdrop.Width);
			source.Bottom = Math.Clamp(source.Bottom, source.Top, backdrop.Height);
			if (source.Width > 0f && source.Height > 0f)
			{
				var destination = new SKRect(
					(frameLeft + source.Left) / dpiScale,
					(frameTop + source.Top) / dpiScale,
					(frameLeft + source.Right) / dpiScale,
					(frameTop + source.Bottom) / dpiScale);
				canvas.DrawImage(backdrop, source, destination, new SKSamplingOptions(SKFilterMode.Nearest));
			}
		}
		DrawSlotHighlight(canvas, bounds, hover == pointer.Pressed);
		DrawSlot(canvas, layout.Slots[hover].Slot, bounds, scene, 1f);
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
			SKRect bounds = GetStaticSlotBounds(layout, index, bar, slotsLeft);
			DrawClock(canvas, bounds, scene.Now, scene.ShowClockSeconds);
			return;
		}
	}

	private void DisposeStaticFrame()
	{
		_staticFrame?.Dispose();
		_staticFrame = null;
		_staticBackdrop?.Dispose();
		_staticBackdrop = null;
		_staticFrameContext = 0;
		_staticLayout = null;
	}
}
