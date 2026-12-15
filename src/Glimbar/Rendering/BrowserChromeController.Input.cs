using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const string EditableElementScript = "(()=>{const e=document.activeElement;if(!e)return false;if(e.isContentEditable)return true;const t=e.tagName;return t==='INPUT'||t==='TEXTAREA'||t==='SELECT'||t==='IFRAME';})()";
	private bool _pageCaptured;
	private bool _panelCaptured;
	private string _address = "";
	private bool _editingAddress;
	private bool _addressSelected;

	private BrowserChromeHitPart HitTestChrome(PixelPoint point)
	{
		var layout = BuildChromeLayout();
		var position = new SKPoint(point.X, point.Y);
		if (layout.Grip.Contains(position)) return BrowserChromeHitPart.Grip;
		if (layout.Back.Contains(position)) return BrowserChromeHitPart.Back;
		if (layout.Video.Contains(position)) return BrowserChromeHitPart.Video;
		if (!layout.Pin.IsEmpty && layout.Pin.Contains(position)) return BrowserChromeHitPart.Pin;
		if (!layout.Puzzle.IsEmpty && layout.Puzzle.Contains(position)) return BrowserChromeHitPart.Extensions;
		for (int i = 0; i < layout.PinnedIcons.Length; i++)
		{
			if (layout.PinnedIcons[i].Contains(position))
			{
				_pinnedIconIndex = i;
				return BrowserChromeHitPart.PinnedExtension;
			}
		}
		if (layout.Hide.Contains(position)) return BrowserChromeHitPart.Hide;
		if (layout.Stop.Contains(position)) return BrowserChromeHitPart.Stop;
		if (layout.Address.Contains(position)) return BrowserChromeHitPart.Address;
		return layout.Page.Contains(position) ? BrowserChromeHitPart.Page : BrowserChromeHitPart.None;
	}

	private int HitTestResizeBorder(PixelPoint point)
	{
		if (_window == null)
		{
			return 0;
		}
		double inset = PageInset * DpiScale;
		bool left = point.X < inset;
		bool right = point.X >= _window.Width - inset;
		// WM_NCHITTEST codes are forwarded unchanged to the drawer's native resize loop.
		if (point.Y < inset) return left ? 13 : right ? 14 : 12;
		if (point.Y >= _window.Height - inset) return left ? 16 : right ? 17 : 15;
		return left ? 10 : right ? 11 : 0;
	}

	private static nint GetCursorHandle(CoreWebView2CompositionController? controller)
	{
		try
		{
			return controller?.Cursor ?? 0;
		}
		catch (Exception ex) when (ex is InvalidOperationException or COMException)
		{
			return 0;
		}
	}

	private nint ResolveCursor(PixelPoint point)
	{
		if (HitTestExtensionsPanel(point))
		{
			return GetCursorHandle(_panelController);
		}
		return HitTestResizeBorder(point) switch
		{
			10 or 11 => Win32NativeApi.LoadCursor(0, 32644),
			12 or 15 => Win32NativeApi.LoadCursor(0, 32645),
			13 or 17 => Win32NativeApi.LoadCursor(0, 32642),
			14 or 16 => Win32NativeApi.LoadCursor(0, 32643),
			_ => HitTestChrome(point) switch
			{
				BrowserChromeHitPart.Page => GetCursorHandle(ActiveController),
				BrowserChromeHitPart.Address => Win32NativeApi.LoadCursor(0, 32513),
				BrowserChromeHitPart.Grip => Win32NativeApi.LoadCursor(0, 32646),
				BrowserChromeHitPart.None => 0,
				_ => Win32NativeApi.LoadCursor(0, 32649)
			}
		};
	}

	private void OnCursorChanged(object? sender, object args)
	{
		if (_window == null || ActiveController == null)
		{
			return;
		}
		var point = _window.MousePosition;
		nint cursor = HitTestExtensionsPanel(point) ? GetCursorHandle(_panelController)
			: HitTestChrome(point) == BrowserChromeHitPart.Page ? GetCursorHandle(ActiveController) : 0;
		if (cursor != 0)
		{
			Win32NativeApi.SetCursor(cursor);
		}
	}

	private bool HitTestExtensionsPanel(PixelPoint point) => _panelOpen && _panelBounds.Contains(point.X, point.Y);

	private void HandlePointerMove(PixelPoint point, uint buttons)
	{
		bool overPanel = _panelCaptured || HitTestExtensionsPanel(point);
		int previousIndex = _pinnedIconIndex;
		var part = overPanel || HitTestResizeBorder(point) != 0 ? BrowserChromeHitPart.None : HitTestChrome(point);
		if (_hovered != part || previousIndex != _pinnedIconIndex)
		{
			_hovered = part;
			RenderChromeFrame();
		}
		if (overPanel)
		{
			SendPanelMouse(CoreWebView2MouseEventKind.Move, buttons, 0, point);
		}
		else if (part == BrowserChromeHitPart.Page || _pageCaptured)
		{
			SendPageMouse(CoreWebView2MouseEventKind.Move, buttons, 0, point);
		}
	}

	private void OnPointerLeave()
	{
		if (_hovered != BrowserChromeHitPart.None)
		{
			_hovered = BrowserChromeHitPart.None;
			RenderChromeFrame();
		}
		SendPageMouse(CoreWebView2MouseEventKind.Leave, 0, 0, default);
		if (_panelOpen)
		{
			SendPanelMouse(CoreWebView2MouseEventKind.Leave, 0, 0, default);
		}
	}

	private void HandlePointerPress(PixelPoint point, bool pressed)
	{
		if (_window == null)
		{
			return;
		}
		if (!pressed)
		{
			ReleasePointer(point);
			return;
		}
		int border = HitTestResizeBorder(point);
		if (border != 0)
		{
			RunMoveResize(border);
			return;
		}
		var part = HitTestChrome(point);
		if (HitTestExtensionsPanel(point))
		{
			MoveFocus(_panelController, "Extensions panel focus");
			_panelCaptured = true;
			Win32NativeApi.SetCapture(_window.Handle);
			SendPanelMouse(CoreWebView2MouseEventKind.LeftButtonDown, 1, 0, point);
			return;
		}
		if (part is not (BrowserChromeHitPart.Extensions or BrowserChromeHitPart.PinnedExtension))
		{
			CloseExtensionPopup();
		}
		if (part != BrowserChromeHitPart.Address && _editingAddress)
		{
			_editingAddress = false;
			_addressSelected = false;
			if (part == BrowserChromeHitPart.Page)
			{
				RenderChromeFrame();
			}
		}
		switch (part)
		{
			case BrowserChromeHitPart.None:
			case BrowserChromeHitPart.Grip:
				RunMoveResize(0);
				break;
			case BrowserChromeHitPart.Back:
				NavigateBack();
				break;
			case BrowserChromeHitPart.Video:
				_ = ToggleVideoOnlyAsync();
				break;
			case BrowserChromeHitPart.Pin:
				_ = PinCurrentSiteAsync();
				break;
			case BrowserChromeHitPart.Extensions:
				ToggleExtensionsMenu(BuildChromeLayout().Puzzle);
				break;
			case BrowserChromeHitPart.PinnedExtension:
				var icons = BuildChromeLayout().PinnedIcons;
				if (_pinnedIconIndex >= 0 && _pinnedIconIndex < icons.Length)
				{
					OpenExtension(_pinnedExtensions[_pinnedIconIndex], icons[_pinnedIconIndex]);
				}
				break;
			case BrowserChromeHitPart.Hide:
				Hide();
				break;
			case BrowserChromeHitPart.Stop:
				Stop();
				break;
			case BrowserChromeHitPart.Address:
				FocusAddressBar();
				break;
			case BrowserChromeHitPart.Page:
				if (!_window.IsNoActivateEnabled() && Win32NativeApi.GetForegroundWindow() != _window.Handle)
				{
					_window.BringToForeground();
				}
				FocusWebView();
				_pageCaptured = true;
				Win32NativeApi.SetCapture(_window.Handle);
				SendPageMouse(CoreWebView2MouseEventKind.LeftButtonDown, 1, 0, point);
				break;
		}
	}

	private void ReleasePointer(PixelPoint point)
	{
		if (_panelCaptured)
		{
			_panelCaptured = false;
			Win32NativeApi.ReleaseCapture();
			SendPanelMouse(CoreWebView2MouseEventKind.LeftButtonUp, 0, 0, point);
		}
		else if (_pageCaptured)
		{
			_pageCaptured = false;
			Win32NativeApi.ReleaseCapture();
			SendPageMouse(CoreWebView2MouseEventKind.LeftButtonUp, 0, 0, point);
			_ = FocusPageForTypingAsync();
		}
	}

	private void HandleDoubleClick(PixelPoint point)
	{
		if (HitTestResizeBorder(point) != 0)
		{
			return;
		}
		switch (HitTestChrome(point))
		{
			case BrowserChromeHitPart.None:
			case BrowserChromeHitPart.Grip:
				_userPositioned = false;
				PositionDrawer(_anchor);
				UpdatePlayerLayout();
				RenderChromeFrame();
				break;
			case BrowserChromeHitPart.Page:
				SendPageMouse(CoreWebView2MouseEventKind.LeftButtonDoubleClick, 1, 0, point);
				break;
		}
	}

	private void HandlePointerWheel(PixelPoint point, int delta)
	{
		if (HitTestExtensionsPanel(point))
		{
			SendPanelMouse(CoreWebView2MouseEventKind.Wheel, 0, (uint)delta, point);
		}
		else if (HitTestChrome(point) == BrowserChromeHitPart.Page)
		{
			SendPageMouse(CoreWebView2MouseEventKind.Wheel, 0, (uint)delta, point);
		}
	}

	private void SendPageMouse(CoreWebView2MouseEventKind kind, uint buttons, uint data, PixelPoint point)
	{
		if (ActiveController is { } page && _mainVisualTarget != null)
		{
			SendMouse(page, BuildChromeLayout().Page, kind, buttons, data, point, "Web player");
		}
	}

	private void SendPanelMouse(CoreWebView2MouseEventKind kind, uint buttons, uint data, PixelPoint point)
	{
		if (_panelController != null)
		{
			SendMouse(_panelController, _panelBounds, kind, buttons, data, point, "Extensions panel");
		}
	}

	private static void SendMouse(CoreWebView2CompositionController controller, SKRect bounds,
		CoreWebView2MouseEventKind kind, uint buttons, uint data, PixelPoint point, string name)
	{
		try
		{
			var position = kind == CoreWebView2MouseEventKind.Leave ? Point.Empty
				: new Point((int)Math.Round(point.X - bounds.Left), (int)Math.Round(point.Y - bounds.Top));
			controller.SendMouseInput(kind, (CoreWebView2MouseEventVirtualKeys)buttons, data, position);
		}
		catch (Exception ex)
		{
			AppLogger.Log($"{name} input: {ex.Message}");
		}
	}

	private static bool IsEscape(CoreWebView2AcceleratorKeyPressedEventArgs args) =>
		args.KeyEventKind is CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown && args.VirtualKey == 27;

	private void HandleAcceleratorKeyPressed(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs args)
	{
		if (IsEscape(args) && (sender == _mainController || sender == _popup?.Controller))
		{
			args.Handled = true;
			HandleEscape();
		}
	}

	private void HandleEscape()
	{
		if (!_hasFullScreenElement)
		{
			Hide();
			return;
		}
		try
		{
			_mainPage?.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen();");
		}
		catch (Exception ex)
		{
			AppLogger.Log("Exit fullscreen: " + ex.Message);
		}
	}

	private void HandleKeyboardShortcut(int key)
	{
		if (!_editingAddress)
		{
			if (key == 27) HandleEscape();
			return;
		}
		bool control = (Win32NativeApi.GetAsyncKeyState(17) & 0x8000) != 0;
		switch (key)
		{
			case 27:
				_editingAddress = false;
				_addressSelected = false;
				FocusWebView();
				RenderChromeFrame();
				break;
			case 13:
				NavigateAddress();
				break;
			case 8:
				_address = _addressSelected || _address.Length == 0 ? "" : _address[..^1];
				_addressSelected = false;
				RenderChromeFrame();
				break;
			case 'A' when control:
				_addressSelected = true;
				RenderChromeFrame();
				break;
			case 'V' when control:
				PasteFromClipboard();
				break;
		}
	}

	private void PasteFromClipboard()
	{
		try
		{
			string text = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "";
			if (text.Length != 0)
			{
				InsertAddressText(text.Replace("\r", "").Replace("\n", "").Trim());
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Paste: " + ex.Message);
		}
	}

	private void HandleCharInput(char character)
	{
		if (_editingAddress && !char.IsControl(character))
		{
			InsertAddressText(character.ToString());
		}
	}

	private void InsertAddressText(string text)
	{
		_address = _addressSelected ? text : _address + text;
		_addressSelected = false;
		RenderChromeFrame();
	}

	private void FocusAddressBar()
	{
		if (_window == null) return;
		if (_videoOnly) _address = "";
		_editingAddress = true;
		_addressSelected = !_videoOnly;
		if (_window.IsNoActivateEnabled()) _window.BringToForeground();
		Win32NativeApi.SetFocus(_window.Handle);
		RenderChromeFrame();
	}

	private void FocusWebView() => MoveFocus(ActiveController, "Focus");

	private static void MoveFocus(CoreWebView2CompositionController? controller, string label)
	{
		try
		{
			controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
		}
		catch (Exception ex)
		{
			AppLogger.Log($"{label}: {ex.Message}");
		}
	}

	private async Task FocusPageForTypingAsync()
	{
		var page = ActivePage;
		if (page == null || _window == null) return;
		try
		{
			if (await page.ExecuteScriptAsync(EditableElementScript) != "true" || page != ActivePage || _window == null)
			{
				return;
			}
			if (Win32NativeApi.GetForegroundWindow() != _window.Handle) _window.BringToForeground();
			Win32NativeApi.SetFocus(_window.Handle);
			FocusWebView();
		}
		catch (Exception ex)
		{
			AppLogger.Log("Focus for typing: " + ex.Message);
		}
	}
}
