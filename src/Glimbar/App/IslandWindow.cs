using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandWindow : IDisposable
{
	private readonly IslandMetrics _metrics;

	public OverlayWindow Overlay { get; } = new();
	public D3D12CompositionRenderer CompositionRenderer { get; } = new()
	{
		FramePacingEnabled = true,
		SkipBusyFrames = true
	};
	public ForegroundWindowWatcher ForegroundWatcher { get; } = new();
	public CardPanelController PanelController { get; }
	public IslandRenderer Renderer { get; }
	public ScrollPhysics ScrollPhysics { get; } = new();
	public MonitorInfo Monitor { get; private set; }
	public bool IsPrimary { get; }
	public bool IsHidden { get; private set; }
	public bool IsFullscreenOrGame { get; set; }
	public double RefreshRate { get; private set; } = 60;
	public volatile Occlusion CurrentOcclusion;
	public volatile bool NeedsRedraw = true;

	public IslandWindow(IslandMetrics metrics, MonitorInfo monitor, bool isPrimary)
	{
		_metrics = metrics;
		Monitor = monitor;
		IsPrimary = isPrimary;
		PanelController = new CardPanelController(metrics);
		Renderer = new IslandRenderer(metrics);
		_hover.OpenRequested += ApplyOpenState;
		Overlay.QuitOnDestroy = isPrimary;
	}

	public void Initialize(AppSettings settings)
	{
		CalculatePlacement(settings);
		Overlay.Create(_leftPx, _topPx, _widthPx, _heightPx);
		BindPointerEvents();
		CompositionRenderer.Initialize(Overlay.Handle, _widthPx, _heightPx);
		RefreshRate = Win32NativeApi.GetWindowRefreshRate(Overlay.Handle);
		ForegroundWatcher.OcclusionChanged += occlusion =>
		{
			CurrentOcclusion = occlusion;
			RequestFrame();
		};
		UpdateOcclusionWatch();
		PanelController.SnapToTargets();
	}

	private void RequestFrame()
	{
		NeedsRedraw = true;
		Overlay.PostWakeMessage();
	}

	public void SetHidden(bool hidden)
	{
		if (hidden == IsHidden)
			return;

		IsHidden = hidden;
		if (hidden)
			ApplyPendingBounds();
		Overlay.SetVisible(!hidden);
		if (!hidden)
		{
			Overlay.BringToTop();
			NeedsRedraw = true;
		}
	}

	public void SetExcludedFromCapture(bool excluded) =>
		Win32NativeApi.SetWindowDisplayAffinity(Overlay.Handle, excluded ? 0x11u : 0u);

	public void Dispose()
	{
		_acrylic?.Dispose();
		_acrylic = null;
		_glassCapture?.Dispose();
		_glassCapture = null;
		ForegroundWatcher.Dispose();
		Renderer.Dispose();
		CompositionRenderer.Dispose();
		Overlay.Dispose();
	}
}
