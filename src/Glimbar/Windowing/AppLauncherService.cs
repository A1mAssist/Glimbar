using System;
using Glimbar.App;
using Glimbar.Platform;

namespace Glimbar.Windowing;

internal sealed class AppLauncherService : IDisposable
{
	private readonly IAppLauncherServices _services;
	private readonly AppLauncherCatalog _catalog = new();
	private AppLauncherPanel? _panel;

	public AppLauncherService(IAppLauncherServices services)
	{
		_services = services;
	}

	public bool IsOpen => _panel?.IsOpen ?? false;

	internal AppLauncherCatalog Catalog => _catalog;

	internal void Hide() => _panel?.Hide();

	public void WarmUpCatalog() => _catalog.WarmUp(_services, () => _services.GetFolderIcon());

	public void Prewarm(AppSettings settings)
	{
		if (!settings.OwnStart || _panel != null)
			return;
		AppLauncherPanel? panel = null;
		try
		{
			string layoutKey = _services.Prepare(settings);
			panel = new AppLauncherPanel(layoutKey, settings, _services, _catalog);
			panel.PrewarmContent();
			panel.Closed += OnPanelClosed;
			_panel = panel;
		}
		catch (Exception exception)
		{
			panel?.Close();
			AppLogger.Log("Start: prewarming the launcher failed: " + exception.Message);
		}
	}

	public void Toggle(AppSettings settings, StartAnchor anchor, StartActions actions, OpenTiming openTiming)
	{
		if (_panel is { IsOpen: true } current)
		{
			current.Hide();
			return;
		}
		if (Environment.TickCount64 - (_panel?.LastInputTick ?? 0) < 250)
			return;

		long openedAt = Environment.TickCount64;
		string layoutKey = _services.Prepare(settings);
		if (_panel is { } cached && cached.LayoutKey != layoutKey)
		{
			cached.Close();
			_panel = null;
		}
		if (_panel == null)
		{
			_panel = new AppLauncherPanel(layoutKey, settings, _services, _catalog);
			_panel.Closed += OnPanelClosed;
		}
		_panel.Show(settings, anchor, actions, openTiming, openedAt);
	}

	public void Dispose()
	{
		_panel?.Close();
		_panel = null;
	}

	private void OnPanelClosed(AppLauncherPanel panel)
	{
		if (ReferenceEquals(_panel, panel))
			_panel = null;
	}
}
