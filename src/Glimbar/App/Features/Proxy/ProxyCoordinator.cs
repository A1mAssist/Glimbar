using System;
using System.Collections.Generic;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Proxy;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Proxy;

internal readonly record struct ProxySurfaceState(bool PanelVisible, bool WidgetPanelVisible, bool DesktopWidgetVisible)
{
	internal bool Any => PanelVisible || WidgetPanelVisible || DesktopWidgetVisible;
}

internal readonly record struct ProxyDesktopViewState(bool ListOpen, int Scroll);

internal sealed class ProxyCoordinator : IDisposable
{
	private sealed class DesktopProxyState
	{
		public bool ListOpen;
		public int Scroll;
	}

	private readonly ProxyControlService _service = new();
	private readonly Dictionary<string, DesktopProxyState> _desktopStates = new(StringComparer.Ordinal);
	private readonly IslandPanelState _panelState;
	private readonly WidgetCoordinator _widgets;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly Action<Action> _post;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private bool _wired;
	private bool _nodeListOpen;
	private int _nodeScroll;
	private int _wheelRemainder;
	private volatile bool _surfaceRelevant;

	internal ProxyCoordinator(
		IslandPanelState panelState,
		WidgetCoordinator widgets,
		DesktopWidgetCoordinator desktopWidgets,
		SettingsCoordinator settingsCoordinator,
		Action<Action> post)
	{
		_panelState = panelState;
		_widgets = widgets;
		_desktopWidgets = desktopWidgets;
		_settingsCoordinator = settingsCoordinator;
		_post = post;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw)
	{
		_display = display;
		_redraw = redraw;
	}

	private ProxySurfaceState Surfaces => new(
		_panelState.IsVisible(CardPanel.Proxy),
		_widgets.IsWidgetPanelVisibleFor(WidgetTiles.Proxy),
		_desktopWidgets.IsVisible(WidgetTiles.Proxy));

	internal ProxySnapshot Snapshot => _service.Snapshot;

	internal bool NodeListOpen => _nodeListOpen;

	internal int NodeScroll => _nodeScroll;

	internal void Wire()
	{
		if (_wired)
			return;
		_wired = true;
		_service.Changed += HandleServiceChanged;
	}

	internal void Configure(bool enabled, string controller, string secret) =>
		_service.Configure(enabled, controller, secret);

	internal void RefreshRelevance() => SetRelevance(Surfaces.Any);

	private void SetRelevance(bool visible)
	{
		if (_surfaceRelevant == visible) return;
		_surfaceRelevant = visible;
		_service.SetSurfaceVisible(visible);
	}

	private void HandleServiceChanged()
	{
		if (!_surfaceRelevant)
			return;
		_post(() =>
		{
			ProxySurfaceState surfaces = Surfaces;
			SetRelevance(surfaces.Any);
			if (!_surfaceRelevant)
				return;
			if (surfaces.DesktopWidgetVisible)
				_desktopWidgets.QueueTileRefresh(WidgetTiles.Proxy);
			_display.InvalidateIsland();
		});
	}

	internal ProxyDesktopViewState GetDesktopState(string widgetName)
	{
		DesktopProxyState state = GetDesktopStateCore(widgetName);
		return new ProxyDesktopViewState(state.ListOpen, state.Scroll);
	}

	private DesktopProxyState GetDesktopStateCore(string widgetName)
	{
		if (!_desktopStates.TryGetValue(widgetName, out DesktopProxyState? state))
		{
			state = new DesktopProxyState();
			_desktopStates[widgetName] = state;
		}
		return state;
	}

	internal void ScrollNodes(IslandWindow window, float y)
	{
		_nodeScroll = window.Renderer.ProxyScrollOffset(y, _nodeScroll);
	}

	internal void ResetNodeList()
	{
		_nodeListOpen = false;
		_nodeScroll = 0;
	}

	internal void HandleClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ProxyList:
				_nodeListOpen = !_nodeListOpen;
				_nodeScroll = 0;
				_wheelRemainder = 0;
				if (_nodeListOpen)
					_service.RequestRefresh();
				break;
			case IslandHit.ProxySettings:
				window.CloseUntilPointerLeaves();
				_settingsCoordinator.OpenSettingsSection("Panels", "Proxy");
				break;
			default:
				ApplyAction(hit);
				break;
		}
	}

	private void ApplyAction(Hit hit)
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
				_ = _service.SetModeAsync(mode);
				break;
			case IslandHit.ProxyNode:
				{
					ProxySnapshot snapshot = _service.Snapshot;
					if (hit.Index >= 0 && hit.Index < snapshot.Nodes.Count)
						_ = _service.SelectNodeAsync(snapshot.Nodes[hit.Index].Name);
				}
				break;
			case IslandHit.ProxyDelay:
				_ = _service.TestDelayAsync();
				break;
			case IslandHit.ProxyRetry:
				_service.Reconnect();
				break;
		}
	}

	internal bool HandleDesktopHit(string widgetName, Hit hit)
	{
		if (hit.Kind is not (IslandHit.ProxyMode or IslandHit.ProxyList or IslandHit.ProxyNode
			or IslandHit.ProxyDelay or IslandHit.ProxyRetry or IslandHit.ProxySettings or IslandHit.ProxyScroll))
			return false;
		DesktopProxyState state = GetDesktopStateCore(widgetName);
		switch (hit.Kind)
		{
			case IslandHit.ProxyList:
				state.ListOpen = !state.ListOpen;
				state.Scroll = 0;
				if (state.ListOpen)
					_service.RequestRefresh();
				break;
			case IslandHit.ProxyScroll:
				{
					ProxySnapshot snapshot = _service.Snapshot;
					int visibleRows = Math.Max(1, IslandRenderer.ProxyWidgetNodeRows);
					int next = WidgetRowMetrics.OffsetForProgress((double)hit.Index / 1000.0,
						snapshot.Nodes.Count, visibleRows);
					if (next != state.Scroll)
					{
						state.Scroll = next;
						_desktopWidgets.InvalidateWidget(widgetName);
					}
					return true;
				}
			case IslandHit.ProxySettings:
				_settingsCoordinator.OpenSettingsSection("Panels", "Proxy");
				return true;
			default:
				ApplyAction(hit);
				break;
		}
		_desktopWidgets.InvalidateWidget(widgetName);
		return true;
	}

	internal bool HandleDesktopWheel(string widgetName, int delta)
	{
		DesktopProxyState state = GetDesktopStateCore(widgetName);
		if (!state.ListOpen)
			return false;
		ProxySnapshot snapshot = _service.Snapshot;
		int visibleRows = Math.Max(1, IslandRenderer.ProxyWidgetNodeRows);
		if (snapshot.Nodes.Count > visibleRows && delta != 0)
		{
			int next = Math.Clamp(state.Scroll - delta, 0, snapshot.Nodes.Count - visibleRows);
			if (next != state.Scroll)
			{
				state.Scroll = next;
				_desktopWidgets.InvalidateWidget(widgetName);
			}
		}
		return true;
	}

	internal bool HandleWheel(IslandWindow window, int delta)
	{
		if (window.PanelController.CurrentPanel != CardPanel.Proxy || !_nodeListOpen)
			return false;
		ProxySnapshot snapshot = _service.Snapshot;
		if (snapshot.Nodes.Count == 0)
			return false;
		int visibleRows = Math.Max(1, window.Renderer.ProxyVisibleRows);
		if (snapshot.Nodes.Count <= visibleRows)
			return true;
		_wheelRemainder += delta;
		int steps = 0;
		while (Math.Abs(_wheelRemainder) >= 120)
		{
			int wheel = Math.Sign(_wheelRemainder) * 120;
			_wheelRemainder -= wheel;
			steps += wheel > 0 ? -1 : 1;
		}
		if (steps != 0)
		{
			_nodeScroll = Math.Clamp(_nodeScroll + steps, 0, snapshot.Nodes.Count - visibleRows);
			_redraw.Request();
		}
		return true;
	}

	internal static ProxySnapshot CreateDemoSnapshot(double nowSeconds)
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

	public void Dispose()
	{
		if (_wired)
		{
			_service.Changed -= HandleServiceChanged;
			_wired = false;
		}
		_service.Dispose();
	}
}
