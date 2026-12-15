using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Vortice.DirectComposition;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private IDCompositionVisual2? _pageContainer;
	private IDCompositionVisual2? _mainVisual;
	private object? _mainVisualTarget;
	private Size _maxDragSize;
	private Color PageBackground => Color.FromArgb(255, _theme.Pill.Red, _theme.Pill.Green, _theme.Pill.Blue);

	private void AttachMainVisual(CoreWebView2CompositionController controller)
	{
		if (_renderer is null) throw new InvalidOperationException("Web player renderer unavailable.");
		var device = _renderer.IDCompositionDesktopDevice;
		_pageContainer = device.CreateVisual();
		_mainVisual = device.CreateVisual();
		_pageContainer.SetBorderMode(BorderMode.Soft).CheckError();
		_mainVisual.SetBorderMode(BorderMode.Soft).CheckError();
		_pageContainer.AddVisual(_mainVisual, true, null).CheckError();
		_renderer.IDCompositionVisual2.AddVisual(_pageContainer, true, null).CheckError();
		_mainVisualTarget = Marshal.GetObjectForIUnknown(_mainVisual.NativePointer);
		controller.RootVisualTarget = _mainVisualTarget;
		controller.IsVisible = _isVisible;
		UpdatePlayerLayout();
	}

	private void SetVisualBounds(IDCompositionVisual2 visual, float left, float top, float width, float height,
		float topRadius, float bottomRadius)
	{
		if (_renderer is null) return;
		visual.SetOffsetX(left).CheckError();
		visual.SetOffsetY(top).CheckError();
		using var clip = _renderer.IDCompositionDesktopDevice.CreateRectangleClip();
		clip.SetLeft(0).CheckError();
		clip.SetTop(0).CheckError();
		clip.SetRight(width).CheckError();
		clip.SetBottom(height).CheckError();
		clip.SetTopLeftRadiusX(topRadius).CheckError();
		clip.SetTopLeftRadiusY(topRadius).CheckError();
		clip.SetTopRightRadiusX(topRadius).CheckError();
		clip.SetTopRightRadiusY(topRadius).CheckError();
		clip.SetBottomLeftRadiusX(bottomRadius).CheckError();
		clip.SetBottomLeftRadiusY(bottomRadius).CheckError();
		clip.SetBottomRightRadiusX(bottomRadius).CheckError();
		clip.SetBottomRightRadiusY(bottomRadius).CheckError();
		visual.SetClip(clip).CheckError();
		_renderer.CommitComposition();
	}

	private void UpdatePlayerLayout(bool resizing = false)
	{
		if (_mainController == null || _renderer == null || _pageContainer == null || _window == null)
		{
			return;
		}
		var layout = BuildChromeLayout();
		int width = Math.Max(1, (int)Math.Round(layout.Page.Width));
		int height = Math.Max(1, (int)Math.Round(layout.Page.Height));
		// While dragging, clip to the current size but only grow the WebView surface.
		_maxDragSize = resizing ? new Size(Math.Max(width, _maxDragSize.Width), Math.Max(height, _maxDragSize.Height)) : default;
		try
		{
			SetVisualBounds(_pageContainer, layout.Page.Left, layout.Page.Top, width, height, layout.PageTopRadius, layout.PageRadius);
			_mainController.RasterizationScale = DpiScale;
			_mainController.Bounds = new Rectangle(Point.Empty, resizing ? _maxDragSize : new Size(width, height));
			if (_popup != null)
			{
				_popup.Controller.RasterizationScale = DpiScale;
				_popup.Controller.Bounds = _mainController.Bounds;
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player layout: " + ex.Message);
		}
	}

	private void UpdatePlayerBackground()
	{
		if (_mainController == null)
		{
			return;
		}
		try
		{
			_mainController.DefaultBackgroundColor = PageBackground;
			if (_popup != null)
			{
				_popup.Controller.DefaultBackgroundColor = _mainController.DefaultBackgroundColor;
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player background: " + ex.Message);
		}
	}

	private static void CloseController(CoreWebView2CompositionController? controller, string name)
	{
		if (controller == null)
		{
			return;
		}
		try
		{
			controller.RootVisualTarget = null;
		}
		catch (Exception ex)
		{
			AppLogger.Log($"{name} detach: {ex.Message}");
		}
		try
		{
			controller.Close();
		}
		catch (Exception ex)
		{
			AppLogger.Log($"{name} close: {ex.Message}");
		}
	}

	private static void ReleaseVisualTarget(object? target, string name)
	{
		if (target == null)
		{
			return;
		}
		try
		{
			Marshal.ReleaseComObject(target);
		}
		catch (Exception ex)
		{
			AppLogger.Log($"{name} release: {ex.Message}");
		}
	}

	private void ReleaseMainVisual()
	{
		ReleaseVisualTarget(_mainVisualTarget, "Web player");
		_mainVisualTarget = null;
		try
		{
			if (_pageContainer != null && _renderer != null)
			{
				if (_mainVisual != null)
				{
					_pageContainer.RemoveVisual(_mainVisual);
				}
				_renderer.IDCompositionVisual2.RemoveVisual(_pageContainer);
				_renderer.CommitComposition();
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player visual: " + ex.Message);
		}
		_mainVisual?.Dispose();
		_mainVisual = null;
		_pageContainer?.Dispose();
		_pageContainer = null;
	}
}
