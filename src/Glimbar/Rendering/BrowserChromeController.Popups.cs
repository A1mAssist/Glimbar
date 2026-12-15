using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Windowing;
using Vortice.DirectComposition;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private PopupPage? _popup;
	private int _popupRequest;

	private async void HandleNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
	{
		var session = _session;
		var previous = _popup;
		PopupPage? replacement = null;
		CoreWebView2Deferral? deferral = null;
		try
		{
			string uri = args.Uri;
			deferral = args.GetDeferral();
			args.Handled = true;
			if (session == null || sender == null ||
				(sender != _mainPage && sender != previous?.Core && sender != _panelPage))
			{
				return;
			}
			int request = ++_popupRequest;
			replacement = await CreatePopupPageAsync(session, request);
			if (session.IsClosed || request != _popupRequest)
			{
				return;
			}
			if (replacement != null && ReferenceEquals(replacement, _popup))
			{
				args.NewWindow = replacement.Core;
			}
			else if (ReferenceEquals(previous, _popup))
			{
				_mainPage?.Navigate(uri);
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("New window: " + ex.Message);
		}
		finally
		{
			// The opener must live until WebView2 consumes the new window.
			try
			{
				deferral?.Complete();
			}
			catch (Exception ex)
			{
				AppLogger.Log("New window: " + ex.Message);
			}
		}
		if (previous != null && replacement != null)
		{
			ClosePopupPage(previous);
		}
		if (sender is CoreWebView2 page && page == _panelPage)
		{
			CloseExtensionPopup();
		}
	}

	private async Task<PopupPage?> CreatePopupPageAsync(WebViewSession session, int request)
	{
		if (_environment == null || _window == null || _renderer == null || _pageContainer == null || _mainVisual == null)
		{
			return null;
		}
		var controller = await _environment.CreateCoreWebView2CompositionControllerAsync(_window.Handle);
		if (session.IsClosed || request != _popupRequest)
		{
			controller.Close();
			return null;
		}
		IDCompositionVisual2? visual = null;
		object? target = null;
		var previous = _popup;
		try
		{
			visual = _renderer.IDCompositionDesktopDevice.CreateVisual();
			visual.SetBorderMode(BorderMode.Soft).CheckError();
			_pageContainer.AddVisual(visual, true, _mainVisual).CheckError();
			target = Marshal.GetObjectForIUnknown(visual.NativePointer);
			controller.RootVisualTarget = target;
			var popup = new PopupPage(controller, visual, target);
			ConfigurePopup(popup);
			_popup = popup;
			controller.IsVisible = _isVisible;
			UpdatePlayerLayout();
			if (_isVisible)
			{
				FocusWebView();
			}
			RenderChromeFrame();
			return popup;
		}
		catch (Exception ex)
		{
			AppLogger.Log("Pop-up page: " + ex.Message);
			_popup = previous;
			ReleasePopup(controller, visual, target);
			return null;
		}
	}

	private void ConfigurePopup(PopupPage popup)
	{
		var controller = popup.Controller;
		ConfigureControllerScale(controller);
		controller.DefaultBackgroundColor = PageBackground;
		controller.CursorChanged += OnCursorChanged;
		controller.AcceleratorKeyPressed += HandleAcceleratorKeyPressed;
		var page = popup.Core;
		ConfigurePageSettings(page.Settings);
		page.NewWindowRequested += HandleNewWindowRequested;
		page.WindowCloseRequested += OnPopupCloseRequested;
		page.SourceChanged += OnPopupSourceChanged;
		page.DocumentTitleChanged += OnTitleChanged;
	}

	private void OnPopupCloseRequested(object? sender, object args)
	{
		UiDispatcher.Post(() =>
		{
			if (sender == _popup?.Core)
			{
				HidePopupPage();
			}
		});
	}

	private void OnPopupSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs args)
	{
		if (!_editingAddress && _popup != null && sender == _popup.Core)
		{
			_address = _popup.Core.Source;
			RenderChromeFrame();
		}
	}

	private void HidePopupPage()
	{
		_popupRequest++;
		if (_popup is not { } popup)
		{
			return;
		}
		_popup = null;
		ClosePopupPage(popup);
		if (!_editingAddress && _mainPage != null && _session != null)
		{
			_address = MainPageAddress;
		}
		if (_isVisible)
		{
			FocusWebView();
		}
		RenderChromeFrame();
	}

	private void ClosePopupPage(PopupPage popup) => ReleasePopup(popup.Controller, popup.Visual, popup.VisualCom);

	private void ReleasePopup(CoreWebView2CompositionController controller, IDCompositionVisual2? visual, object? target)
	{
		CloseController(controller, "Pop-up");
		ReleaseVisualTarget(target, "Pop-up");
		if (visual == null)
		{
			return;
		}
		try
		{
			_pageContainer?.RemoveVisual(visual);
			_renderer?.CommitComposition();
		}
		catch (Exception ex)
		{
			AppLogger.Log("Pop-up visual: " + ex.Message);
		}
		visual.Dispose();
	}
}
