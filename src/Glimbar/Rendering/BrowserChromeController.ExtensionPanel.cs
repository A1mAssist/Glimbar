using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using SkiaSharp;
using Vortice.DirectComposition;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const int MaxPopupWidth = 800;
	private const int MaxPopupHeight = 600;
	private const float PanelMargin = 4;
	private CoreWebView2CompositionController? _panelController;
	private CoreWebView2? _panelPage;
	private IDCompositionVisual2? _panelContainer;
	private IDCompositionVisual2? _panelVisual;
	private object? _panelVisualTarget;
	private Task<CoreWebView2CompositionController?>? _panelCreation;
	private bool _panelOpen;
	private SKRect _panelBounds;
	private SKRect _panelAnchor;
	private string? _popupExtensionId;
	private int _panelRequest;

	private async Task<CoreWebView2CompositionController?> GetPanelControllerAsync()
	{
		if (_panelController != null) return _panelController;
		if (_panelCreation != null) return await _panelCreation;
		if (_session is null) return null;
		var session = _session;
		try
		{
			_panelCreation = CreatePanelControllerAsync(session);
			return await _panelCreation;
		}
		finally
		{
			if (!session.IsClosed) _panelCreation = null;
		}
	}

	private async Task<CoreWebView2CompositionController?> CreatePanelControllerAsync(WebViewSession session)
	{
		try
		{
			if (_environment is null || _window is not { } window || _renderer is not { } renderer) return null;
			var controller = await _environment.CreateCoreWebView2CompositionControllerAsync(window.Handle);
			if (session.IsClosed || session != _session || window != _window || renderer != _renderer)
			{
				controller.Close();
				return null;
			}
			_panelController = controller;
			var device = renderer.IDCompositionDesktopDevice;
			_panelContainer = device.CreateVisual();
			_panelVisual = device.CreateVisual();
			_panelContainer.SetBorderMode(BorderMode.Soft).CheckError();
			_panelContainer.AddVisual(_panelVisual, true, null).CheckError();
			renderer.IDCompositionVisual2.AddVisual(_panelContainer, false, null).CheckError();
			_panelVisualTarget = Marshal.GetObjectForIUnknown(_panelVisual.NativePointer);
			controller.RootVisualTarget = _panelVisualTarget;
			ConfigureControllerScale(controller);
			controller.DefaultBackgroundColor = PageBackground;
			var page = _panelPage = controller.CoreWebView2;
			page.Settings.AreDefaultContextMenusEnabled = false;
			page.Settings.IsStatusBarEnabled = false;
			page.Settings.IsZoomControlEnabled = false;
			page.WebMessageReceived += OnPanelMessage;
			page.NewWindowRequested += HandleNewWindowRequested;
			page.NavigationCompleted += OnPanelNavigationCompleted;
			controller.CursorChanged += OnCursorChanged;
			controller.AcceleratorKeyPressed += OnPanelAccelerator;
			return controller;
		}
		catch (Exception ex)
		{
			if (!session.IsClosed) DisposeExtensionsPanel();
			AppLogger.Log("Extensions panel: " + ex.Message);
			return null;
		}
	}

	private void OnPanelMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
	{
		if (sender == _panelPage) HandleExtensionAction(args.TryGetWebMessageAsString());
	}

	private void OnPanelNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
	{
		if (sender == _panelPage && _popupExtensionId != null)
		{
			_ = MeasureExtensionPopupAsync(_panelRequest);
		}
	}

	private void OnPanelAccelerator(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs args)
	{
		if (sender == _panelController && IsEscape(args))
		{
			args.Handled = true;
			CloseExtensionPopup();
		}
	}

	private void ToggleExtensionsMenu(SKRect anchor)
	{
		if (_panelOpen && _popupExtensionId == null)
		{
			CloseExtensionPopup();
			return;
		}
		_panelAnchor = anchor;
		_ = ShowExtensionPanelAsync();
	}

	private void OpenExtension(ExtensionView view, SKRect anchor)
	{
		if (view.Popup == null)
		{
			OpenExtensionOptions(view);
			return;
		}
		if (_panelOpen && _popupExtensionId == view.LoadedId)
		{
			CloseExtensionPopup();
			return;
		}
		_panelAnchor = anchor;
		_ = ShowExtensionPanelAsync(view);
	}

	private void OpenExtensionOptions(ExtensionView view)
	{
		if (view.Options == null) return;
		CloseExtensionPopup();
		_mainPage?.Navigate(view.GetExtensionUrl(view.Options));
	}

	private async Task ShowExtensionPanelAsync(ExtensionView? view = null)
	{
		int request = ++_panelRequest;
		var controller = await GetPanelControllerAsync();
		if (controller == null || request != _panelRequest || controller != _panelController || _panelPage is not { } page) return;
		if (view is { Popup: null }) return;
		_popupExtensionId = view?.LoadedId;
		controller.ZoomFactor = 1;
		if (view == null)
		{
			int rows = Math.Max(1, _extensionViews.Count);
			PlaceExtensionPopup(280, 46 + rows * 44 + 44);
			page.NavigateToString(BuildExtensionsPanelHtml());
		}
		else
		{
			PlaceExtensionPopup(MaxPopupWidth, MaxPopupHeight);
			page.Navigate(view.GetExtensionUrl(view.Popup));
		}
		controller.IsVisible = true;
		_panelOpen = true;
		MoveFocus(controller, "Extensions panel focus");
		RenderChromeFrame();
	}

	private async Task MeasureExtensionPopupAsync(int request)
	{
		foreach (int delay in new[] { 350, 900 })
		{
			await Task.Delay(delay);
			if (!_panelOpen || request != _panelRequest || _panelPage is not { } page || _panelController is not { } controller) return;
			try
			{
				string response = await page.ExecuteScriptAsync(WebPlayerResources.MeasurePopupScript);
				if (!_panelOpen || request != _panelRequest || page != _panelPage || controller != _panelController) return;
				string? json = JsonSerializer.Deserialize<string>(response);
				if (json == null || JsonSerializer.Deserialize<int[]>(json) is not [var width, var height]
					|| width < 60 || height < 40) continue;
				float scale = (float)DpiScale;
				float available = (BuildChromeLayout().Page.Width - 2 * PanelMargin * scale) / scale;
				double zoom = Math.Clamp(available / Math.Min(width, MaxPopupWidth), 0.6, 1.0);
				if (Math.Abs(controller.ZoomFactor - zoom) > 0.01)
				{
					controller.ZoomFactor = zoom;
				}
				PlaceExtensionPopup((int)Math.Ceiling(Math.Clamp(width, 160, MaxPopupWidth) * zoom),
					(int)Math.Ceiling(Math.Clamp(height, 60, MaxPopupHeight) * zoom));
			}
			catch (Exception ex) when (ex is JsonException or InvalidOperationException or COMException)
			{
				AppLogger.Log("Extension popup size: " + ex.Message);
				return;
			}
		}
	}

	private void PlaceExtensionPopup(int width, int height)
	{
		if (_panelController == null || _panelContainer == null || _renderer == null || _window == null) return;
		float scale = (float)DpiScale;
		float margin = PanelMargin * scale;
		SKRect page = BuildChromeLayout().Page;
		float panelWidth = MathF.Min(width * scale, page.Width - 2 * margin);
		float panelHeight = MathF.Min(height * scale, page.Height - 2 * margin);
		float right = MathF.Min(_panelAnchor.Right + margin, page.Right - margin);
		float left = MathF.Max(page.Left + margin, right - panelWidth);
		_panelBounds = SKRect.Create(MathF.Round(left), MathF.Round(page.Top + margin), MathF.Round(panelWidth), MathF.Round(panelHeight));
		try
		{
			_panelController.Bounds = new Rectangle(0, 0, (int)_panelBounds.Width, (int)_panelBounds.Height);
			float radius = 12 * scale;
			SetVisualBounds(_panelContainer, _panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height, radius, radius);
		}
		catch (Exception ex)
		{
			AppLogger.Log("Extensions panel place: " + ex.Message);
		}
	}

	private void CloseExtensionPopup()
	{
		_panelRequest++;
		if (!_panelOpen) return;
		_panelOpen = false;
		_panelCaptured = false;
		_popupExtensionId = null;
		try
		{
			if (_panelController is { } controller) controller.IsVisible = false;
			_panelPage?.Navigate("about:blank");
		}
		catch (Exception ex)
		{
			AppLogger.Log("Extensions panel close: " + ex.Message);
		}
		RenderChromeFrame();
	}

	private void DisposeExtensionsPanel()
	{
		_panelRequest++;
		_panelOpen = false;
		_panelCaptured = false;
		_popupExtensionId = null;
		_panelCreation = null;
		_panelPage = null;
		CloseController(_panelController, "Extensions panel");
		_panelController = null;
		ReleaseVisualTarget(_panelVisualTarget, "Extensions panel");
		_panelVisualTarget = null;
		try
		{
			if (_panelContainer != null) _renderer?.IDCompositionVisual2.RemoveVisual(_panelContainer);
		}
		catch (Exception ex)
		{
			AppLogger.Log("Extensions panel visual: " + ex.Message);
		}
		_panelVisual?.Dispose();
		_panelVisual = null;
		_panelContainer?.Dispose();
		_panelContainer = null;
	}
}
