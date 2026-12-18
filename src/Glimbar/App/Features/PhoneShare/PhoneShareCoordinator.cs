using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
	private readonly Func<AppSettings> _settings;
	private readonly Func<string?> _demoMode;
	private readonly Func<IReadOnlyList<ShelfItem>> _shelfItems;
	private readonly Func<IReadOnlyList<ClipboardEntry>> _clipboardEntries;
	private readonly Func<string?> _clipboardCurrent;
	private readonly float _expandedWidth;
	private readonly LiquidMorphService _liquidMorph;
	private readonly Action<string> _openPath;
	private readonly Action<Action> _post;
	private readonly Action _invalidateIsland;
	private readonly Action<AppSettings> _replaceSettings;
	private readonly Action<string, string, NoticeGlyph> _notify;
	private readonly Action<PhoneDrawerWidget> _styleDrawer;
	private readonly Action<string> _onFileReceived;
	private readonly Action<string> _onTextReceived;
	private PhoneDrawerWidget? _drawer;
	private bool _receiving;
	private volatile PhoneViewSnapshot _viewSnapshot = PhoneViewSnapshot.Empty;
	private IslandWindow? _shelfWindow;
	private int _viewVersion;
	private double _startedAt;
	private volatile string[] _clipboardProcesses = Array.Empty<string>();
	private bool _wired;

	internal PhoneShareCoordinator(
		Func<AppSettings> settings,
		Func<string?> demoMode,
		Func<IReadOnlyList<ShelfItem>> shelfItems,
		Func<IReadOnlyList<ClipboardEntry>> clipboardEntries,
		Func<string?> clipboardCurrent,
		float expandedWidth,
		LiquidMorphService liquidMorph,
		Action<string> openPath,
		Action<Action> post,
		Action invalidateIsland,
		Action<AppSettings> replaceSettings,
		Action<string, string, NoticeGlyph> notify,
		Action<PhoneDrawerWidget> styleDrawer,
		Action<string> onFileReceived,
		Action<string> onTextReceived)
	{
		_settings = settings;
		_demoMode = demoMode;
		_shelfItems = shelfItems;
		_clipboardEntries = clipboardEntries;
		_clipboardCurrent = clipboardCurrent;
		_expandedWidth = expandedWidth;
		_liquidMorph = liquidMorph;
		_openPath = openPath;
		_post = post;
		_invalidateIsland = invalidateIsland;
		_replaceSettings = replaceSettings;
		_notify = notify;
		_styleDrawer = styleDrawer;
		_onFileReceived = onFileReceived;
		_onTextReceived = onTextReceived;
	}

	internal bool Receiving => _receiving;
	internal PhoneShareState DemoState => _demoState.Value;

	internal void Wire()
	{
		if (_wired)
			return;
		_wired = true;
		_server.StatusChanged += _invalidateIsland;
		_server.FileReceived += path =>
		{
			_onFileReceived(path);
			_invalidateIsland();
		};
		_server.TextReceived += text =>
		{
			_onTextReceived(text);
			_invalidateIsland();
		};
	}

	private PhoneDrawerWidget GetDrawer()
	{
		if (_drawer is { } existing)
			return existing;
		PhoneDrawerWidget drawer = new(() => _viewSnapshot, () => _openPath("ms-settings:network-status"),
			ToggleSharing, _expandedWidth, _liquidMorph);
		_styleDrawer(drawer);
		drawer.Closed += () =>
		{
			if (!drawer.IsOpen())
			{
				int closedVersion = Volatile.Read(in _viewVersion);
				_post(() =>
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
		AppSettings settings = _settings();
		if (!_server.Active)
			return PhoneShareState.Empty;
		return new PhoneShareState(true, _server.Url, _server.QrModules, _server.Downloads, _server.Uploads,
			_server.IsPublicNetwork ? "public" : "", _receiving, settings.PhoneShareCopiedText);
	}

	internal PhonePageExtras GetPageExtras()
	{
		AppSettings settings = _settings();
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
		AppSettings settings = _settings();
		_clipboardProcesses = ClipboardSnapshot(settings, _server.Active, _clipboardEntries(), _clipboardCurrent());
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
		_post(() =>
		{
			AppSettings settings = _settings();
			_replaceSettings(settings with { PhoneShareCopiedText = !settings.PhoneShareCopiedText });
			_viewSnapshot = GetViewSnapshot();
			_drawer?.RequestRender();
		});
	}

	private PhoneViewSnapshot GetViewSnapshot() => new(GetViewState(), _shelfItems());

	private PhoneShareState GetViewState()
	{
		if (_demoMode() != "phone")
			return GetShareState();
		PhoneShareState value = _demoState.Value;
		value.Receiving = _receiving;
		value.ClipboardOnPhone = _settings().PhoneShareCopiedText;
		return value;
	}

	internal void Open(IslandWindow window, bool sharing, double nowSeconds)
	{
		_receiving = sharing;
		Interlocked.Increment(ref _viewVersion);
		if (!_server.Active && _demoMode() != "phone")
		{
			if (!_server.TryStart(() => _shelfItems(), GetPageExtras))
			{
				_notify(GlimbarLocalization.Translate("Send to phone"),
					GlimbarLocalization.Translate("No Wi-Fi or Ethernet network to share on."), NoticeGlyph.Phone);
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
		_invalidateIsland();
	}

	internal void Tick(double nowSeconds)
	{
		AppSettings settings = _settings();
		if (_server.Active && (nowSeconds - _startedAt > 900.0 || !settings.PhoneShare))
		{
			bool expired = nowSeconds - _startedAt > 900.0;
			Stop();
			if (expired)
				_notify(GlimbarLocalization.Translate("Send to phone"),
					GlimbarLocalization.Translate("The code expired after 15 minutes."), NoticeGlyph.Phone);
		}
		PhoneDrawerWidget? drawer = _drawer;
		if (drawer == null)
			return;
		if (!_server.Active && _demoMode() != "phone")
		{
			if (drawer.IsOpen())
				drawer.Close();
			CloseDrawer();
			return;
		}
		PhoneViewSnapshot previous = _viewSnapshot;
		PhoneShareState state = GetViewState();
		IReadOnlyList<ShelfItem> shelf = _shelfItems();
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
			_server.StatusChanged -= _invalidateIsland;
			_wired = false;
		}
		_server.Dispose();
		_drawer?.Dispose();
	}
}
