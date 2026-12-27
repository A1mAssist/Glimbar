using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandWindow : IDisposable
{
	private readonly IslandMetrics _metrics;
	private bool _hiddenByPlacement;
	private bool _fullscreenHudOnly;
	private bool _snapSuppressed;
	private bool _overlayShown = true;
	private volatile bool _topmostCheckRequested;
	private readonly IslandWindowControlAvoidance _windowControls = new();

	public OverlayWindow Overlay { get; } = new();
	public D3D12CompositionRenderer CompositionRenderer { get; } = new()
	{
		FramePacingEnabled = true,
		SkipBusyFrames = true
	};
	public ForegroundWindowWatcher ForegroundWatcher { get; }
	public CardPanelController PanelController { get; }
	public IslandRenderer Renderer { get; }
	public ScrollPhysics ScrollPhysics { get; } = new();
	public MonitorInfo Monitor { get; private set; }
	public bool IsPrimary { get; }
	public bool IsHidden { get; private set; }
	public bool IsSnapSuppressed => _snapSuppressed;
	public bool IsFullscreenHudOnly => _fullscreenHudOnly;
	public bool IsFullscreenOrGame { get; set; }
	internal bool IsGame { get; set; }
	internal bool IsBusyScreen => IsGame || CurrentOcclusion == Occlusion.Fullscreen;
	internal bool AllowsFullscreenAlerts(AppSettings settings) => IsGame ? settings.NotificationsInGames : settings.NotificationsInFullscreen;
	public double RefreshRate { get; private set; } = 60;
	public volatile Occlusion CurrentOcclusion;
	public volatile bool NeedsRedraw = true;
	public PetSession? PetSession { get; private set; }
	public PetPose LastPetPose { get; set; }
	public bool IsPointerOverPet { get; private set; }
	public int PetPointerSide { get; private set; }

	public void EnsurePetSession(PetKind kind)
	{
		if (PetSession?.Definition.Kind == kind)
			return;
		PetSession = new PetSession(kind, Environment.TickCount ^ (GetHashCode() * 397));
		LastPetPose = default;
		IsPointerOverPet = false;
		PetPointerSide = 0;
		NeedsRedraw = true;
	}

	public void PokePet(double now)
	{
		if (PetSession is null)
			return;
		PetSession.Interact(now);
		Renderer.StartPressBounce(IslandHit.Pet);
		NeedsRedraw = true;
	}

	public void NotifyPet(double now, PetEffect effect)
	{
		if (PetSession is null)
			return;
		PetSession.Notify(now, effect);
		NeedsRedraw = true;
	}

	public IslandWindow(IslandMetrics metrics, MonitorInfo monitor, bool isPrimary, ForegroundWindowWatcher? primaryEvents = null)
	{
		_metrics = metrics;
		Monitor = monitor;
		IsPrimary = isPrimary;
		PanelController = new CardPanelController(metrics);
		Renderer = new IslandRenderer(metrics);
		ForegroundWatcher = new ForegroundWindowWatcher(primaryEvents);
		_hover.OpenRequested += ApplyOpenState;
		Overlay.QuitOnDestroy = IsPrimary;
	}

	public void Initialize(AppSettings settings)
	{
		CalculatePlacement(settings);
		Overlay.Create(_leftPx, _topPx, _widthPx, _heightPx);
		if (IsPrimary)
			Overlay.SetGlobalMouseInput(true);
		_windowControls.Attach(Overlay.Handle, () => Overlay.PostWakeMessage());
		ForegroundWatcher.TopmostOrderChanged += _windowControls.RequestScan;
		ForegroundWatcher.TopmostOrderChanged += RequestTopmostCheck;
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

	public void RequestTopmostCheck()
	{
		_topmostCheckRequested = true;
		// Every island receives this order change on the same window thread.
		if (IsPrimary) Overlay.PostWakeMessage();
	}

	public bool ConsumeTopmostCheckRequest()
	{
		if (!_topmostCheckRequested)
			return false;
		_topmostCheckRequested = false;
		return true;
	}

	private void RequestFrame()
	{
		NeedsRedraw = true;
		Overlay.PostWakeMessage();
	}

	public void SetHidden(bool hidden)
	{
		if (_hiddenByPlacement == hidden)
			return;

		_hiddenByPlacement = hidden;
		if (hidden)
		{
			_hover.Cancel("the island was hidden");
			_pointerOnSurface = false;
			Overlay.SetClickThrough(true);
			PanelController.SnapPresence(_snapSuppressed ? 0f : 1f);
			ApplyPendingBounds();
			HideOverlay();
		}
		else
		{
			TryPresentOverlay();
		}
		RefreshGlassCaptureState();
	}

	public void SetFullscreenHudOnly(bool hudOnly)
	{
		if (_fullscreenHudOnly == hudOnly)
			return;

		_fullscreenHudOnly = hudOnly;
		PanelController.SetFullscreenHudOnly(hudOnly);
		if (hudOnly)
		{
			_hover.Cancel("a full-screen game is covering the island");
			_pointerOnSurface = false;
			Overlay.SetClickThrough(true);
			if (_hiddenByPlacement)
				PanelController.SnapToTargets();
		}
	}

	// Windows' snap flyout sits right over the island while a window is dragged to the top.
	// Step aside smoothly instead of toggling the whole overlay off and on.
	public void SetSnapSuppressed(bool suppressed)
	{
		if (_snapSuppressed == suppressed)
			return;

		_snapSuppressed = suppressed;
		if (suppressed)
		{
			_hover.Cancel("Windows' snap overlay came over it");
			_pointerOnSurface = false;
			Overlay.SetClickThrough(true);
			PanelController.SetSnapOccluded(true);
			if (_hiddenByPlacement || !_overlayShown)
				PanelController.SnapPresence(0f);
			NeedsRedraw = true;
			SettlePresentation();
		}
		else
		{
			PanelController.SetSnapOccluded(false);
			TryPresentOverlay();
			NeedsRedraw = true;
		}
	}

	public void SettlePresentation()
	{
		if (_hiddenByPlacement || !_snapSuppressed || !PanelController.IsFullyReceded)
			return;

		HideOverlay();
	}

	public void AdvanceAnimations(float elapsed)
	{
		float before = PanelController.Presence;
		PanelController.AdvanceAnimations(elapsed);
		if (MathF.Abs(PanelController.Presence - before) > 0.0001f)
			NeedsRedraw = true;
		SettlePresentation();
		if (_fullscreenHudOnly && PanelController.Mode != IslandMode.Hud && PanelController.HudProgress <= 0.001f)
		{
			SetFullscreenHudOnly(false);
			PanelController.SnapToTargets();
			SetHidden(true);
		}
	}

	private void TryPresentOverlay()
	{
		if (_hiddenByPlacement || _screenshotSessionActive)
			return;
		if (_snapSuppressed)
		{
			if (!_overlayShown)
				PanelController.SnapPresence(0f);
			return;
		}
		if (!_overlayShown)
		{
			_overlayShown = true;
			IsHidden = false;
			if (PanelController.Presence > 0.999f)
				Renderer.SyncCompanionWhileHidden(PanelController);
			Overlay.SetVisible(true);
		}
		Overlay.BringToTop();
		UpdateGlassUnderlayShape();
		NeedsRedraw = true;
	}

	private void HideOverlay()
	{
		Renderer.SyncCompanionWhileHidden(PanelController);
		IsHidden = true;
		if (_overlayShown)
		{
			_overlayShown = false;
			Overlay.SetVisible(false);
			_glassUnderlay?.Hide();
			Renderer.ResetGlassSurfaceShader();
		}
	}

	public void SetExcludedFromCapture(bool excluded)
	{
		Win32NativeApi.SetWindowDisplayAffinity(Overlay.Handle, excluded ? 0x11u : 0u);
		_glassUnderlay?.SyncCaptureExclusion(Overlay.Handle);
	}

	public void Dispose()
	{
		_windowControls.Dispose();
		_acrylic?.Dispose();
		_acrylic = null;
		Overlay.SetUnderlayWindow(0);
		_glassUnderlay?.Dispose();
		_glassUnderlay = null;
		_glassRegionPath.Dispose();
		_glassCapture?.Dispose();
		_glassCapture = null;
		ForegroundWatcher.Dispose();
		Renderer.Dispose();
		CompositionRenderer.Dispose();
		Overlay.Dispose();
	}
}
