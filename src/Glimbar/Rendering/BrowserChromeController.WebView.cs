using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const string PlayerHost = "player.glimbar";
	private const string BrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-accelerated-video-decode --disable-direct-composition-video-overlays --disable-features=CalculateNativeWinOcclusion";

	private CoreWebView2Environment? _environment;
	private CoreWebView2CompositionController? _mainController;
	private CoreWebView2? _mainPage;
	private WebViewSession? _session;
	private bool _hasFullScreenElement;
	private bool _videoOnly;
	private CoreWebView2CompositionController? ActiveController => _popup?.Controller ?? _mainController;
	private CoreWebView2? ActivePage => _popup?.Core ?? _mainPage;
	private string MainPageAddress => _videoOnly ? GlimbarLocalization.Translate("Video only") : _mainPage?.Source ?? string.Empty;

	// Each initialization owns its callbacks, including while a replacement is starting.
	internal sealed class WebViewSession(string initialUrl)
	{
		internal string? PendingUrl { get; set; } = initialUrl;
		internal bool IsClosed { get; private set; }
		private bool _restoringExtensions;
		private bool _restoreRequested;
		private Action? _detachFirstNavigation;

		internal void StartFirstNavigation<TEventArgs>(Action<string> navigate, Action<EventHandler<TEventArgs>> subscribe,
			Action<EventHandler<TEventArgs>> unsubscribe, Action restore)
		{
			if (IsClosed || PendingUrl == null) return;
			string url = PendingUrl;
			PendingUrl = null;
			navigate(url);
			if (IsClosed) return;
			EventHandler<TEventArgs> handler = OnFirstNavigationCompleted;
			_detachFirstNavigation = () => unsubscribe(handler);
			subscribe(handler);

			void OnFirstNavigationCompleted(object? sender, TEventArgs args)
			{
				if (DetachFirstNavigation() && !IsClosed)
				{
					restore();
				}
			}
		}

		private bool DetachFirstNavigation()
		{
			var detach = _detachFirstNavigation;
			if (detach == null) return false;
			_detachFirstNavigation = null;
			detach();
			return true;
		}

		internal async Task RestoreExtensionsAsync(Func<Task> synchronize)
		{
			if (IsClosed) return;
			if (_restoringExtensions)
			{
				_restoreRequested = true;
				return;
			}
			_restoringExtensions = true;
			try
			{
				do
				{
					_restoreRequested = false;
					await synchronize();
				}
				while (_restoreRequested && !IsClosed);
			}
			finally
			{
				_restoringExtensions = false;
			}
		}

		internal void Close()
		{
			IsClosed = true;
			DetachFirstNavigation();
		}
	}

	private void OpenSite(string url, bool siteChanged)
	{
		if (_session == null)
		{
			_session = new WebViewSession(url);
			_ = InitializeWebViewAsync(_session);
		}
		else if (siteChanged)
		{
			if (_session.PendingUrl != null)
			{
				_session.PendingUrl = url;
				return;
			}
			HidePopupPage();
			_mainPage?.Navigate(url);
		}
	}

	private async Task InitializeWebViewAsync(WebViewSession session)
	{
		try
		{
			string? folder = Environment.GetEnvironmentVariable("GLIMBAR_WEBPLAYER_DATA");
			if (string.IsNullOrEmpty(folder))
			{
				folder = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "webplayer");
			}
			var options = new CoreWebView2EnvironmentOptions
			{
				Language = GlimbarLocalization.CurrentLanguage.Code,
				AdditionalBrowserArguments = BrowserArguments,
				AreBrowserExtensionsEnabled = true
			};
			var environment = await CoreWebView2Environment.CreateAsync(null, folder, options);
			if (session.IsClosed || _window == null)
			{
				return;
			}
			_environment = environment;
			var controller = await environment.CreateCoreWebView2CompositionControllerAsync(_window.Handle);
			if (session.IsClosed || _window == null)
			{
				controller.Close();
				return;
			}

			_mainController = controller;
			var page = _mainPage = controller.CoreWebView2;
			ConfigureControllerScale(controller);
			controller.CursorChanged += OnCursorChanged;
			AttachMainVisual(controller);
			ConfigurePageSettings(page.Settings);
			page.ProcessFailed += OnProcessFailed;
			page.NewWindowRequested += HandleNewWindowRequested;
			page.SetVirtualHostNameToFolderMapping(PlayerHost, EnsurePlayerPage(), CoreWebView2HostResourceAccessKind.Allow);
			page.SourceChanged += OnMainSourceChanged;
			page.DocumentTitleChanged += OnTitleChanged;
			controller.AcceleratorKeyPressed += HandleAcceleratorKeyPressed;
			page.ContainsFullScreenElementChanged += OnFullScreenChanged;
			UpdatePlayerBackground();
			await page.AddScriptToExecuteOnDocumentCreatedAsync(WebPlayerResources.YouTubePlayerScript);
			if (session.IsClosed || _window == null)
			{
				return;
			}

			StartVideoProbe(session);
			session.StartFirstNavigation<CoreWebView2NavigationCompletedEventArgs>(page.Navigate,
				handler => page.NavigationCompleted += handler,
				handler => page.NavigationCompleted -= handler,
				RequestExtensionRestore);
		}
		catch (Exception ex)
		{
			if (session.IsClosed)
			{
				return;
			}
			AppLogger.Log("WebView2 unavailable: " + ex.Message);
			CloseWebViews();
			_address = GlimbarLocalization.Translate("The web player needs the Microsoft Edge WebView2 runtime.");
			RenderChromeFrame();
		}
	}

	private static string EnsurePlayerPage()
	{
		string folder = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "webplayer-page");
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, "video.html");
		try
		{
			if (!File.Exists(path) || File.ReadAllText(path) != WebPlayerResources.VideoPage)
			{
				File.WriteAllText(path, WebPlayerResources.VideoPage);
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Player page: " + ex.Message);
		}
		return folder;
	}

	private void ConfigureControllerScale(CoreWebView2CompositionController controller)
	{
		controller.ShouldDetectMonitorScaleChanges = false;
		controller.RasterizationScale = DpiScale;
	}

	private static void ConfigurePageSettings(CoreWebView2Settings settings)
	{
		settings.AreDefaultContextMenusEnabled = false;
		settings.IsStatusBarEnabled = false;
		settings.AreDevToolsEnabled = false;
		settings.IsZoomControlEnabled = false;
		settings.IsGeneralAutofillEnabled = true;
		settings.IsPasswordAutosaveEnabled = true;
	}

	private void OnMainSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs args)
	{
		if (sender != _mainPage || _mainPage == null)
		{
			return;
		}
		string source = _mainPage.Source;
		_videoOnly = source.Contains(PlayerHost, StringComparison.OrdinalIgnoreCase);
		_pageHost = Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) ? uri.Host : "";
		if (!_editingAddress && _popup == null)
		{
			_address = MainPageAddress;
			RenderChromeFrame();
		}
	}

	private void OnTitleChanged(object? sender, object args)
	{
		if (sender == _mainPage || sender == _popup?.Core)
		{
			RenderChromeFrame();
		}
	}

	private void OnFullScreenChanged(object? sender, object args)
	{
		if (sender == _mainPage && _mainPage != null)
		{
			_hasFullScreenElement = _mainPage.ContainsFullScreenElement;
		}
	}

	private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
	{
		AppLogger.Log($"Web player: {args.ProcessFailedKind} ({args.Reason}, exit code {args.ExitCode})");
		if (args.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited || sender != _mainPage)
		{
			return;
		}
		UiDispatcher.Post(() =>
		{
			if (sender == _mainPage)
			{
				RecoverPlayer();
			}
		});
	}

	private void SetPagesVisible(bool visible)
	{
		if (_mainController != null)
		{
			_mainController.IsVisible = visible;
		}
		if (_popup != null)
		{
			_popup.Controller.IsVisible = visible;
		}
	}

	private void CloseWebViews()
	{
		StopVideoProbe();
		try
		{
			_session?.Close();
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player detach: " + ex.Message);
		}
		_session = null;
		HidePopupPage();
		var controller = _mainController;
		_mainController = null;
		_mainPage = null;
		CloseController(controller, "Web player");
		ReleaseMainVisual();
		_glassCapture.Dispose();
		DisposeExtensionsPanel();
		ClearExtensionViews();
		_environment = null;
		_pinFeedbackAt = 0;
		_hasFullScreenElement = false;
		_videoOnly = false;
		_pageCaptured = false;
		_sizeBeforeVideo = null;
		_pageHost = "";
	}
}
