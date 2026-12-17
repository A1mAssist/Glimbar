using System;
using System.Collections.Generic;
using Glimbar.Core.Proxy;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private sealed class DesktopProxyState
	{
		public bool ListOpen;
		public int Scroll;
	}

	private bool _proxyNodeListOpen;
	private int _proxyNodeScroll;
	private int _proxyWheelRemainder;
	private readonly Dictionary<string, DesktopProxyState> _desktopProxyStates = new(StringComparer.Ordinal);

	private DesktopProxyState GetDesktopProxyState(string widgetName)
	{
		if (!_desktopProxyStates.TryGetValue(widgetName, out DesktopProxyState? state))
		{
			state = new DesktopProxyState();
			_desktopProxyStates[widgetName] = state;
		}
		return state;
	}

	private void InvalidateDesktopProxyWidget(string widgetName)
	{
		_desktopSchedule = default;
		_desktopWidgetInvalidationQueue.Enqueue(widgetName);
		InvalidateIsland();
	}

	private void HandleProxyClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ProxyList:
				_proxyNodeListOpen = !_proxyNodeListOpen;
				_proxyNodeScroll = 0;
				_proxyWheelRemainder = 0;
				if (_proxyNodeListOpen)
					_proxyControlService.RequestRefresh();
				break;
			case IslandHit.ProxySettings:
				window.CloseUntilPointerLeaves();
				OpenSettingsSection("Panels", "Proxy");
				break;
			default:
				ApplyProxyAction(hit);
				break;
		}
	}

	private void ApplyProxyAction(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ProxyMode:
				ProxyMode mode = hit.Index switch
				{
					1 => ProxyMode.Global,
					2 => ProxyMode.Direct,
					_ => ProxyMode.Rule
				};
				_ = _proxyControlService.SetModeAsync(mode);
				break;
			case IslandHit.ProxyNode:
				{
					ProxySnapshot snapshot = _proxyControlService.Snapshot;
					if (hit.Index >= 0 && hit.Index < snapshot.Nodes.Count)
						_ = _proxyControlService.SelectNodeAsync(snapshot.Nodes[hit.Index].Name);
				}
				break;
			case IslandHit.ProxyDelay:
				_ = _proxyControlService.TestDelayAsync();
				break;
			case IslandHit.ProxyRetry:
				_proxyControlService.Reconnect();
				break;
		}
	}

	private void HandleDesktopProxyHit(string widgetName, Hit hit)
	{
		DesktopProxyState state = GetDesktopProxyState(widgetName);
		switch (hit.Kind)
		{
			case IslandHit.ProxyList:
				state.ListOpen = !state.ListOpen;
				state.Scroll = 0;
				if (state.ListOpen)
					_proxyControlService.RequestRefresh();
				break;
			case IslandHit.ProxyScroll:
				{
					ProxySnapshot snapshot = _proxyControlService.Snapshot;
					int visibleRows = Math.Max(1, IslandRenderer.ProxyWidgetNodeRows);
					int next = WidgetRowMetrics.OffsetForProgress((double)hit.Index / 1000.0,
						snapshot.Nodes.Count, visibleRows);
					if (next != state.Scroll)
					{
						state.Scroll = next;
						InvalidateDesktopProxyWidget(widgetName);
					}
					return;
				}
			case IslandHit.ProxySettings:
				OpenSettingsSection("Panels", "Proxy");
				return;
			default:
				ApplyProxyAction(hit);
				break;
		}
		InvalidateDesktopProxyWidget(widgetName);
	}

	private bool HandleDesktopProxyWheel(string widgetName, int delta)
	{
		DesktopProxyState state = GetDesktopProxyState(widgetName);
		if (!state.ListOpen)
			return false;
		ProxySnapshot snapshot = _proxyControlService.Snapshot;
		int visibleRows = Math.Max(1, IslandRenderer.ProxyWidgetNodeRows);
		if (snapshot.Nodes.Count > visibleRows && delta != 0)
		{
			int next = Math.Clamp(state.Scroll - delta, 0, snapshot.Nodes.Count - visibleRows);
			if (next != state.Scroll)
			{
				state.Scroll = next;
				InvalidateDesktopProxyWidget(widgetName);
			}
		}
		return true;
	}

	private bool HandleProxyWheel(IslandWindow window, int delta)
	{
		if (window.PanelController.CurrentPanel != CardPanel.Proxy || !_proxyNodeListOpen)
			return false;
		ProxySnapshot snapshot = _proxyControlService.Snapshot;
		if (snapshot.Nodes.Count == 0)
			return false;
		int visibleRows = Math.Max(1, window.Renderer.ProxyVisibleRows);
		if (snapshot.Nodes.Count <= visibleRows)
			return true;
		_proxyWheelRemainder += delta;
		int steps = 0;
		while (Math.Abs(_proxyWheelRemainder) >= 120)
		{
			int wheel = Math.Sign(_proxyWheelRemainder) * 120;
			_proxyWheelRemainder -= wheel;
			steps += wheel > 0 ? -1 : 1;
		}
		if (steps != 0)
		{
			_proxyNodeScroll = Math.Clamp(_proxyNodeScroll + steps, 0, snapshot.Nodes.Count - visibleRows);
			_redraw.Request();
		}
		return true;
	}

	private static ProxySnapshot CreateDemoProxySnapshot(double nowSeconds)
	{
		ProxyNodeInfo[] nodes =
		[
			new("Singapore 02", 38, false, true),
			new("Japan Tokyo", 54, false, false),
			new("Hong Kong 01", 67, false, false),
			new("United States", 142, false, false),
			new("Auto select", 38, true, false),
			new("Streaming", null, true, false)
		];
		float[] download = new float[32];
		float[] upload = new float[32];
		for (int index = 0; index < download.Length; index++)
		{
			double phase = index * 0.31 + nowSeconds * 0.55;
			download[index] = (float)(180_000 + 130_000 * Math.Max(0.0, Math.Sin(phase)) + 35_000 * Math.Sin(phase * 2.7));
			upload[index] = (float)(34_000 + 28_000 * Math.Max(0.0, Math.Cos(phase * 1.3)) + 8_000 * Math.Sin(phase * 2.1));
		}
		return new ProxySnapshot
		{
			Enabled = true,
			State = ProxyConnectionState.Connected,
			Client = ProxyClientKind.ClashParty,
			Mode = ProxyMode.Rule,
			GroupName = "Proxy",
			SelectedName = "Singapore 02",
			CurrentNode = "Singapore 02",
			CurrentDelayMs = 38,
			Nodes = nodes,
			DownloadBytesPerSecond = download[^1],
			UploadBytesPerSecond = upload[^1],
			DownloadSamples = download,
			UploadSamples = upload,
			SystemProxyEnabled = true,
			SystemProxyServer = "127.0.0.1:7890"
		};
	}
}
