using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed class DwmThumbnailSession : IDisposable
{
	private struct DwmThumbnailProperties
	{
		public uint Flags;

		public NativeRect DestinationRect;

		public NativeRect SourceRect;

		public byte Opacity;

		[MarshalAs(UnmanagedType.Bool)]
		public bool Visible;

		[MarshalAs(UnmanagedType.Bool)]
		public bool SourceClientAreaOnly;
	}

	private nint _thumbnailHandle;

	private nint _sourceWindow;

	private nint _destinationWindow;
	private ThumbnailUpdateState? _lastAppliedState;
	private NativeRect? _sourceFrameBounds;
	private double _sourceBoundsCheckedAt = double.NegativeInfinity;
	private double _retryAfterSeconds;
	private nint _retrySourceWindow;
	private nint _retryDestinationWindow;
	private bool _lastSourceMinimized;
	private bool _hasSourceMinimized;

	private const uint DestinationRectFlag = 1u;
	private const uint SourceRectFlag = 2u;
	private const uint OpacityFlag = 4u;
	private const uint VisibleFlag = 8u;
	private const uint SourceClientAreaOnlyFlag = 16u;
	private const int ExtendedFrameBounds = 9;
	private const double SourceBoundsRefreshSeconds = 0.5;
	private const double RetryDelaySeconds = 0.5;
	// Windows draws a thin system border inside the extended frame; DWM thumbnails include it.
	internal const int FrameBorderInset = 2;

	internal readonly record struct ThumbnailUpdateState(NativeRect Destination, NativeRect? Source,
		byte Opacity, bool SourceMinimized);

	internal bool LastAttemptFailed { get; private set; }

	internal static bool NeedsPropertyUpdate(ThumbnailUpdateState? previous, ThumbnailUpdateState next) =>
		previous != next;

	public bool IsRegistered() => _thumbnailHandle != 0;

	public bool TryUpdateThumbnail(nint destinationWindow, nint sourceWindow, NativeRect destinationBounds,
		byte opacity, bool sourceMinimized = false, bool cropToFrame = true) =>
		TryUpdateThumbnail(destinationWindow, sourceWindow, destinationBounds, opacity, sourceMinimized,
			Environment.TickCount64 / 1000d, cropToFrame);

	public bool TryUpdateThumbnail(nint destinationWindow, nint sourceWindow, NativeRect destinationBounds,
		byte opacity, bool sourceMinimized, double nowSeconds, bool cropToFrame = true)
	{
		LastAttemptFailed = false;
		if (IsRegistered() && (sourceWindow != _sourceWindow || destinationWindow != _destinationWindow))
		{
			ReleaseThumbnail();
		}
		if (!IsRegistered())
		{
			if (_retrySourceWindow == sourceWindow && _retryDestinationWindow == destinationWindow
				&& nowSeconds < _retryAfterSeconds)
			{
				return false;
			}
			if (DwmRegisterThumbnail(destinationWindow, sourceWindow, out var thumbnail) != 0 || thumbnail == 0)
			{
				ScheduleRetry(sourceWindow, destinationWindow, nowSeconds);
				return false;
			}
			_thumbnailHandle = thumbnail;
			_sourceWindow = sourceWindow;
			_destinationWindow = destinationWindow;
			_lastAppliedState = null;
			_sourceBoundsCheckedAt = double.NegativeInfinity;
			_hasSourceMinimized = false;
		}

		bool useFrameSource = cropToFrame && !sourceMinimized;
		if (!_hasSourceMinimized || _lastSourceMinimized != sourceMinimized
			|| nowSeconds - _sourceBoundsCheckedAt >= SourceBoundsRefreshSeconds)
		{
			_sourceFrameBounds = useFrameSource ? GetSourceFrameBounds(sourceWindow) : null;
			_sourceBoundsCheckedAt = nowSeconds;
			_lastSourceMinimized = sourceMinimized;
			_hasSourceMinimized = true;
		}

		var state = new ThumbnailUpdateState(destinationBounds,
			useFrameSource ? _sourceFrameBounds : null, opacity, sourceMinimized);
		if (!NeedsPropertyUpdate(_lastAppliedState, state))
		{
			return true;
		}

		var properties = new DwmThumbnailProperties
		{
			Flags = DestinationRectFlag | OpacityFlag | VisibleFlag | SourceClientAreaOnlyFlag,
			DestinationRect = destinationBounds,
			Opacity = opacity,
			Visible = true,
			SourceClientAreaOnly = false
		};
		if (state.Source is { } sourceBounds)
		{
			properties.Flags |= SourceRectFlag;
			properties.SourceRect = sourceBounds;
		}
		if (DwmUpdateThumbnailProperties(_thumbnailHandle, ref properties) == 0)
		{
			_lastAppliedState = state;
			return true;
		}
		ReleaseThumbnail();
		ScheduleRetry(sourceWindow, destinationWindow, nowSeconds);
		LastAttemptFailed = true;
		return false;
	}

	private void ScheduleRetry(nint sourceWindow, nint destinationWindow, double nowSeconds)
	{
		_retrySourceWindow = sourceWindow;
		_retryDestinationWindow = destinationWindow;
		_retryAfterSeconds = nowSeconds + RetryDelaySeconds;
		LastAttemptFailed = true;
	}

	public void ReleaseThumbnail()
	{
		if (_thumbnailHandle != 0)
		{
			DwmUnregisterThumbnail(_thumbnailHandle);
		}
		_thumbnailHandle = 0;
		_sourceWindow = 0;
		_destinationWindow = 0;
		_lastAppliedState = null;
		_sourceFrameBounds = null;
		_sourceBoundsCheckedAt = double.NegativeInfinity;
		_hasSourceMinimized = false;
		_retryAfterSeconds = 0;
		_retrySourceWindow = 0;
		_retryDestinationWindow = 0;
	}

	public void Dispose()
	{
		ReleaseThumbnail();
	}

	private static NativeRect? GetSourceFrameBounds(nint sourceWindow)
	{
		if (!Win32NativeApi.GetWindowRect(sourceWindow, out NativeRect bounds)
			|| DwmGetWindowAttribute(sourceWindow, ExtendedFrameBounds, out var frame, Marshal.SizeOf<NativeRect>()) != 0)
		{
			return null;
		}
		int insetX = Math.Min(FrameBorderInset, Math.Max(0, (frame.Width - 2) / 2));
		int insetY = Math.Min(FrameBorderInset, Math.Max(0, (frame.Height - 2) / 2));
		var crop = new NativeRect
		{
			Left = frame.Left - bounds.Left + insetX,
			Top = frame.Top - bounds.Top + insetY,
			Right = frame.Right - bounds.Left - insetX,
			Bottom = frame.Bottom - bounds.Top - insetY
		};
		return crop.Right > crop.Left && crop.Bottom > crop.Top ? crop : null;
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmRegisterThumbnail")]
	private static extern int DwmRegisterThumbnail(nint destinationWindow, nint sourceWindow, out nint thumbnail);

	[DllImport("dwmapi.dll", EntryPoint = "DwmUnregisterThumbnail")]
	private static extern int DwmUnregisterThumbnail(nint thumbnail);

	[DllImport("dwmapi.dll", EntryPoint = "DwmUpdateThumbnailProperties")]
	private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref DwmThumbnailProperties properties);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeRect bounds, int size);
}
