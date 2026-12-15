using System;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;
using Vortice.DirectComposition;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	public enum BrowserChromeHitPart
	{
		None,
		Grip,
		Back,
		Address,
		Video,
		Pin,
		Hide,
		Stop,
		Page,
		Extensions,
		PinnedExtension
	}

	public record struct BrowserChromeLayout(SKRect Grip, SKRect Back, SKRect Address, SKRect Video, SKRect Pin, SKRect Hide, SKRect Stop, SKRect Page, float Radius, float PageRadius, float PageTopRadius, float Scale, SKRect Puzzle, SKRect[] PinnedIcons);

	public sealed record ExtensionView(BrowserExtension Extension, string LoadedId, string? Popup,
		string? Options, SKImage? Icon, string IconDataUri)
	{
		public string GetExtensionUrl(string path) => $"chrome-extension://{LoadedId}/{path}";
	}

	public sealed record PopupPage(CoreWebView2CompositionController Controller, IDCompositionVisual2 Visual, object VisualCom)
	{
		public CoreWebView2 Core { get; } = Controller.CoreWebView2;
	}

	public static readonly IReadOnlyList<WebSite> BuiltInSites = Array.AsReadOnly<WebSite>(
	[
		new("ytmusic", "YT Music", "https://music.youtube.com/"),
		new("youtube", "YouTube", "https://www.youtube.com/"),
		new("spotify", "Spotify", "https://open.spotify.com/")
	]);

	public static readonly WebSite AddSite = new("add", "Add a site", "https://www.google.com/");

	private GlimbarDrawerWindow? _window;
	private D3D12CompositionRenderer? _renderer;
	private WebSite? _currentSite;
	private string _siteKey = "";
	private volatile string _pageHost = "";
	private volatile bool _isVisible;
	private volatile bool _clickThrough;
	private volatile bool _noActivate;
	private ThemePalette _theme = ThemePalette.Resolve("black", "white");
	private double _cornerRadius = 36;
	private readonly WindowCaptureRegion _glassCapture = new();
	private bool _glassEnabled;
	private double _captureFrameRate = 24;
	private Action? _pendingReveal;

	public event Action? StateChanged;
	public event Action<string, string, string>? SitePinRequested;
	public event Action<IReadOnlyList<BrowserExtension>>? ExtensionsChanged;
	public event Action? ExtensionManagerRequested;
	public Func<string, bool>? IsKnownUrl { get; set; }

	public bool IsVisible => _isVisible;
	public string CurrentSiteKey => _siteKey;
	public bool HasWebView => _mainController != null;
	public string CurrentHost => _pageHost;

	public void SetGlassCapture(bool enabled, double frameRate)
	{
		UiDispatcher.Post(() =>
		{
			_glassEnabled = enabled;
			_captureFrameRate = frameRate;
			UpdateGlassCapture();
			RenderChromeFrame();
		});
	}

	private void UpdateGlassCapture()
	{
		_glassCapture.UpdateCapture(_window?.Handle ?? 0, _glassEnabled && _isVisible && _window != null,
			_captureFrameRate, OnBackdropChanged);
	}

	private void OnBackdropChanged() => UiDispatcher.Post(RenderChromeFrame);

	public void SetTheme(ThemePalette theme, double cornerRadius)
	{
		_theme = theme;
		_cornerRadius = cornerRadius;
		UiDispatcher.Post(() =>
		{
			UpdatePlayerBackground();
			RenderChromeFrame();
		});
	}

	public void Show(WebSite site, NativeRect anchor, double scale)
	{
		UiDispatcher.Post(() => ShowDrawer(site, anchor));
	}

	public void Toggle(WebSite site, NativeRect anchor, double scale)
	{
		if (_isVisible && _siteKey == site.Key)
		{
			Hide();
		}
		else
		{
			Show(site, anchor, scale);
		}
	}

	private void ShowDrawer(WebSite site, NativeRect anchor)
	{
		CancelReopenRetry();
		try
		{
			EnsureDrawerWindow();
			bool siteChanged = _siteKey != site.Key;
			_siteKey = site.Key;
			_currentSite = site;
			_anchor = anchor;
			PositionDrawer(anchor);

			bool activate = !_clickThrough;
			bool animate = !_window.IsVisible && activate;
			if (animate)
			{
				BeginReveal();
			}
			else
			{
				_window.SetVisible(true, activate);
			}
			SetPagesVisible(true);
			_isVisible = true;
			UpdateGlassCapture();
			OpenSite(site.Url, siteChanged);
			if (activate && !animate)
			{
				FocusCurrentSite();
			}
			RenderChromeFrame();
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player could not open: " + ex.Message);
			_isVisible = false;
		}
		StateChanged?.Invoke();
	}

	private void BeginReveal()
	{
		Action? reveal = null;
		reveal = CompleteReveal;
		_pendingReveal = reveal;
		LiquidMorphController.AnimateExpansion(GetDrawerBounds(), ScaledCornerRadius, _pendingReveal);

		void CompleteReveal()
		{
			if (!ReferenceEquals(_pendingReveal, reveal) || !_isVisible || _window == null)
			{
				return;
			}
			_pendingReveal = null;
			_window.SetVisible(true, !_clickThrough);
			if (!_clickThrough)
			{
				FocusCurrentSite();
			}
			RenderChromeFrame();
		}
	}

	private void FocusCurrentSite()
	{
		if (_siteKey == AddSite.Key)
		{
			FocusAddressBar();
		}
		else
		{
			FocusWebView();
		}
	}

	private void EndReveal()
	{
		if (_window is { IsVisible: true } && !_clickThrough)
		{
			LiquidMorphController.AnimateCollapse(GetDrawerBounds(), ScaledCornerRadius);
		}
		else if (_isVisible && _pendingReveal != null)
		{
			LiquidMorphController.CancelExpansion(_pendingReveal);
		}
		_pendingReveal = null;
	}

	public void SetClickThrough(bool enabled)
	{
		if (_clickThrough == enabled)
		{
			return;
		}
		_clickThrough = enabled;
		UiDispatcher.Post(() =>
		{
			if (!_inMoveResize)
			{
				_window?.SetClickThrough(_clickThrough);
			}
		});
	}

	public void SetNoActivate(bool enabled)
	{
		if (_noActivate == enabled)
		{
			return;
		}
		_noActivate = enabled;
		UiDispatcher.Post(() =>
		{
			if (!_inMoveResize)
			{
				_window?.SetNoActivate(_noActivate);
			}
		});
	}

	public void Hide() => UiDispatcher.Post(HideDrawer);

	private void HideDrawer()
	{
		CancelReopenRetry();
		SetPagesVisible(false);
		EndReveal();
		_window?.SetVisible(false);
		_isVisible = false;
		UpdateGlassCapture();
		_editingAddress = false;
		StateChanged?.Invoke();
	}

	public void Stop() => UiDispatcher.Post(StopPlayer);

	private void StopPlayer()
	{
		CancelReopenRetry();
		if (!_inMoveResize)
		{
			EndReveal();
		}
		_window?.SetVisible(false);
		_isVisible = false;
		_editingAddress = false;
		if (_inMoveResize)
		{
			_stopAfterMoveResize = true;
			return;
		}
		TearDownPlayer();
		StateChanged?.Invoke();
	}
}
