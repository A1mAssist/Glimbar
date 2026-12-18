using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Shelf;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using Glimbar.Widgets;
using SkiaSharp;

namespace Glimbar.App.Features.PhoneShare;

internal sealed class PhoneShareCoordinator : IDisposable
{
	private readonly PhoneShareServer _server = new();
	private readonly Lazy<PhoneShareState> _demoState = new(PhoneShareServer.CreateDemoState);
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly NotificationCoordinator _notifications;
	private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly float _expandedWidth;
	private readonly LiquidMorphService _liquidMorph;
	// Built later in composition; sharing is wired by the lifecycle after all are constructed.
	private DemoCoordinator _demo = null!;
	private SettingsPreferencesCoordinator _settingsPreferences = null!;
	private DisplayCoordinator _display = null!;
	private LifecycleCoordinator _lifecycle = null!;
	private PhoneDrawerWidget? _drawer;
	private bool _receiving;
	private volatile PhoneViewSnapshot _viewSnapshot = PhoneViewSnapshot.Empty;
	private IslandWindow? _shelfWindow;
	private int _viewVersion;
	private double _startedAt;
	private volatile string[] _clipboardProcesses = Array.Empty<string>();
	private bool _wired;

	internal PhoneShareCoordinator(
		SettingsCoordinator settingsCoordinator,
		ShelfCoordinator shelf,
		ClipboardCoordinator clipboard,
		NotificationCoordinator notifications,
		PerformanceDiagnosticsCoordinator performance,
		float expandedWidth,
		LiquidMorphService liquidMorph)
	{
		_settingsCoordinator = settingsCoordinator;
		_shelf = shelf;
		_clipboard = clipboard;
		_notifications = notifications;
		_performance = performance;
		_expandedWidth = expandedWidth;
		_liquidMorph = liquidMorph;
	}

	internal void AttachCollaborators(
		DemoCoordinator demo,
		SettingsPreferencesCoordinator settingsPreferences,
		DisplayCoordinator display,
		LifecycleCoordinator lifecycle)
	{
		_demo = demo;
		_settingsPreferences = settingsPreferences;
		_display = display;
		_lifecycle = lifecycle;
	}

	internal bool Receiving => _receiving;
	internal PhoneShareState DemoState => _demoState.Value;

	internal void Wire()
	{
		if (_wired)
			return;
		_wired = true;
		_server.StatusChanged += _display.InvalidateIsland;
		_server.FileReceived += path =>
		{
			_shelf.EnqueuePhoneFile(path);
			_display.InvalidateIsland();
		};
		_server.TextReceived += text =>
		{
			_clipboard.EnqueueIncomingText(text);
			_display.InvalidateIsland();
		};
	}

	private PhoneDrawerWidget GetDrawer()
	{
		if (_drawer is { } existing)
			return existing;
		PhoneDrawerWidget drawer = new(() => _viewSnapshot, () => NotificationCoordinator.OpenPath("ms-settings:network-status"),
			ToggleSharing, _expandedWidth, _liquidMorph);
		_settingsPreferences.ApplyPhoneDrawerTheme(drawer, _settingsCoordinator.Current);
		(bool On, double Fps) glass = _performance.GlassCaptureState;
		drawer.SetGlassEffect(glass.On, glass.Fps);
		drawer.Closed += () =>
		{
			if (!drawer.IsOpen())
			{
				int closedVersion = Volatile.Read(in _viewVersion);
				_lifecycle.PostToMainThread(() =>
				{
					if (closedVersion == _viewVersion)
					{
						if (_server.Active)
							Stop();
						CloseDrawer();
					}
				});
			}
		};
		_drawer = drawer;
		return drawer;
	}

	internal PhoneShareState GetShareState()
	{
		AppSettings settings = _settingsCoordinator.Current;
		if (!_server.Active)
			return PhoneShareState.Empty;
		return new PhoneShareState(true, _server.Url, _server.QrModules, _server.Downloads, _server.Uploads,
			_server.IsPublicNetwork ? "public" : "", _receiving, settings.PhoneShareCopiedText);
	}

	internal PhonePageExtras GetPageExtras()
	{
		AppSettings settings = _settingsCoordinator.Current;
		SKColor color = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom).Accent;
		return new PhonePageExtras(Environment.MachineName, $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}",
			settings.PhoneShare && settings.PhoneShareCopiedText ? _clipboardProcesses : null);
	}

	internal void Stop()
	{
		_server.Stop();
		_clipboardProcesses = [];
	}

	internal void RefreshClipboard()
	{
		AppSettings settings = _settingsCoordinator.Current;
		_clipboardProcesses = ClipboardSnapshot(settings, _server.Active, _clipboard.HistoryEntries, _clipboard.CurrentEntryKey);
	}

	internal static string[] ClipboardSnapshot(AppSettings settings, bool active,
		IReadOnlyList<ClipboardEntry> entries, string? current)
	{
		if (!active || !settings.PhoneShare || !settings.PhoneShareCopiedText) return [];
		if (entries.Count == 0) return string.IsNullOrEmpty(current) ? [] : [current];
		return entries.Where(entry => !entry.IsImage && !entry.IsFiles)
			.OrderByDescending(entry => entry.At).Take(PhoneFilePageRenderer.MaximumClipCount)
			.Select(entry => entry.Text).ToArray();
	}

	private void ToggleSharing()
	{
		_lifecycle.PostToMainThread(() =>
		{
			AppSettings settings = _settingsCoordinator.Current;
			_settingsPreferences.ReplaceSettings(settings with { PhoneShareCopiedText = !settings.PhoneShareCopiedText });
			_viewSnapshot = GetViewSnapshot();
			_drawer?.RequestRender();
		});
	}

	private PhoneViewSnapshot GetViewSnapshot() => new(GetViewState(), _shelf.ItemsSnapshot);

	private PhoneShareState GetViewState()
	{
		if (_demo.Mode != "phone")
			return GetShareState();
		PhoneShareState value = _demoState.Value;
		value.Receiving = _receiving;
		value.ClipboardOnPhone = _settingsCoordinator.Current.PhoneShareCopiedText;
		return value;
	}

	internal void Open(IslandWindow window, bool sharing, double nowSeconds)
	{
		_receiving = sharing;
		Interlocked.Increment(ref _viewVersion);
		if (!_server.Active && _demo.Mode != "phone")
		{
			if (!_server.TryStart(() => _shelf.ItemsSnapshot, GetPageExtras))
			{
				_notifications.Show(GlimbarLocalization.Translate("Send to phone"),
					GlimbarLocalization.Translate("No Wi-Fi or Ethernet network to share on."), null, 0f, NoticeGlyph.Phone);
				return;
			}
			_startedAt = nowSeconds;
			RefreshClipboard();
		}
		_viewSnapshot = GetViewSnapshot();
		if (_shelfWindow != window)
			CloseDrawer();
		_shelfWindow = window;
		window.PanelController.SelectPanel(CardPanel.Shelf);
		window.SetHeldOpen(true);
		GetDrawer().Open(window.GetCompactScreenBounds());
		_display.InvalidateIsland();
	}

	internal void Tick(double nowSeconds)
	{
		AppSettings settings = _settingsCoordinator.Current;
		if (_server.Active && (nowSeconds - _startedAt > 900.0 || !settings.PhoneShare))
		{
			bool expired = nowSeconds - _startedAt > 900.0;
			Stop();
			if (expired)
				_notifications.Show(GlimbarLocalization.Translate("Send to phone"),
					GlimbarLocalization.Translate("The code expired after 15 minutes."), null, 0f, NoticeGlyph.Phone);
		}
		PhoneDrawerWidget? drawer = _drawer;
		if (drawer == null)
			return;
		if (!_server.Active && _demo.Mode != "phone")
		{
			if (drawer.IsOpen())
				drawer.Close();
			CloseDrawer();
			return;
		}
		PhoneViewSnapshot previous = _viewSnapshot;
		PhoneShareState state = GetViewState();
		IReadOnlyList<ShelfItem> shelf = _shelf.ItemsSnapshot;
		if (state != previous.State || shelf != previous.Shelf)
		{
			_viewSnapshot = new PhoneViewSnapshot(state, shelf);
			drawer.RequestRender();
		}
	}

	private void CloseDrawer()
	{
		_shelfWindow?.ReleaseOpenHold();
		_shelfWindow = null;
	}

	internal void RequestRender() => _drawer?.RequestRender();

	internal void ApplyTheme(ThemePalette palette, float revealWidth) =>
		_drawer?.ApplyTheme(palette, revealWidth);

	internal void SetGlassEffect(bool on, double fps) => _drawer?.SetGlassEffect(on, fps);

	internal void SetSuspended(bool suspended) => _drawer?.SetSuspended(suspended);

	internal void ShowCloseConfirm() => _drawer?.ShowCloseConfirm();

	public void Dispose()
	{
		if (_wired)
		{
			_server.StatusChanged -= _display.InvalidateIsland;
			_wired = false;
		}
		_server.Dispose();
		_drawer?.Dispose();
	}
}
