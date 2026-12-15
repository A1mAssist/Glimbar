using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Widgets;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private PhoneDrawerWidget PhoneDrawerWidget => _phoneDrawer ?? (_phoneDrawer = CreatePhoneDrawer());

	private PhoneDrawerWidget CreatePhoneDrawer()
	{
		PhoneDrawerWidget drawer = new PhoneDrawerWidget(() => _phoneViewSnapshot, () =>
		{
			OpenPath("ms-settings:network-status");
		}, TogglePhoneSharing, _islandMetrics.ExpandedWidth);
		drawer.ApplyTheme(ThemePalette.Resolve(ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom), ComputeRevealWidth(_settings, 0.6f));
		drawer.SetGlassEffect(_fpsCounterState.On, _fpsCounterState.Fps);
		drawer.Closed += () =>
		{
			if (!drawer.IsOpen())
			{
				int closedVersion = Volatile.Read(in _phoneViewVersion);
				PostToMainThread(() =>
				{
					if (closedVersion == _phoneViewVersion)
					{
						if (_phoneShareServer.Active)
						{
							StopPhoneShare();
						}
						ClosePhoneDrawer();
					}
				});
			}
		};
		return drawer;
	}

	private PhoneShareState GetPhoneShareState()
	{
		if (!_phoneShareServer.Active)
		{
			return PhoneShareState.Empty;
		}
		return new PhoneShareState(true, _phoneShareServer.Url, _phoneShareServer.QrModules, _phoneShareServer.Downloads, _phoneShareServer.Uploads, _phoneShareServer.IsPublicNetwork ? "public" : "", _phoneReceiving, _settings.PhoneShareCopiedText);
	}

	private PhonePageExtras GetPhonePageExtras()
	{
		AppSettings settings = Volatile.Read(ref _settings);
		SKColor sKColor = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom).Accent;
		string machineName = Environment.MachineName;
		return new PhonePageExtras(machineName, $"#{sKColor.Red:X2}{sKColor.Green:X2}{sKColor.Blue:X2}", settings.PhoneShare && settings.PhoneShareCopiedText ? _phoneClipboardProcesses : null);
	}

	private void StopPhoneShare()
	{
		_phoneShareServer.Stop();
		_phoneClipboardProcesses = [];
	}

	private void RefreshPhoneClipboard() => _phoneClipboardProcesses = PhoneClipboardSnapshot(
		_settings, _phoneShareServer.Active, _clipboardHistoryStore.Entries, _clipboardHistoryStore.CurrentEntryKey);

	internal static string[] PhoneClipboardSnapshot(AppSettings settings, bool active,
		IReadOnlyList<ClipboardEntry> entries, string? current)
	{
		if (!active || !settings.PhoneShare || !settings.PhoneShareCopiedText) return [];
		if (entries.Count == 0) return string.IsNullOrEmpty(current) ? [] : [current];
		return entries.Where(entry => !entry.IsImage && !entry.IsFiles)
			.OrderByDescending(entry => entry.At).Take(PhoneFilePageRenderer.MaximumClipCount)
			.Select(entry => entry.Text).ToArray();
	}

	private void TogglePhoneSharing()
	{
		PostToMainThread(() =>
		{
			ReplaceSettings(_settings with { PhoneShareCopiedText = !_settings.PhoneShareCopiedText });
			_phoneViewSnapshot = GetPhoneViewSnapshot();
			_phoneDrawer?.RequestRender();
		});
	}

	private PhoneViewSnapshot GetPhoneViewSnapshot() => new(GetPhoneViewState(), _shelfItemsSnapshot);

	private PhoneShareState GetPhoneViewState()
	{
		if (DemoMode != "phone")
		{
			return GetPhoneShareState();
		}
		PhoneShareState value = DemoPhoneState.Value;
		value.Receiving = _phoneReceiving;
		value.ClipboardOnPhone = _settings.PhoneShareCopiedText;
		return value;
	}

	private void OpenPhoneShare(IslandWindow window, bool sharing, double nowSeconds)
	{
		_phoneReceiving = sharing;
		Interlocked.Increment(ref _phoneViewVersion);
		if (!_phoneShareServer.Active && DemoMode != "phone")
		{
			if (!_phoneShareServer.TryStart(() => _shelfItemsSnapshot, GetPhonePageExtras))
			{
				ShowNotification(GlimbarLocalization.Translate("Send to phone"), GlimbarLocalization.Translate("No Wi-Fi or Ethernet network to share on."), null, 0f, NoticeGlyph.Phone);
				return;
			}
			_phoneShareStartedAt = nowSeconds;
			RefreshPhoneClipboard();
		}
		_phoneViewSnapshot = GetPhoneViewSnapshot();
		if (_phoneShelfWindow != window)
		{
			ClosePhoneDrawer();
		}
		_phoneShelfWindow = window;
		window.PanelController.SelectPanel(CardPanel.Shelf);
		window.SetHeldOpen(true);
		PhoneDrawerWidget.Open(window.GetCompactScreenBounds());
		InvalidateIsland();
	}

	private void TickPhoneShare(double nowSeconds)
	{
		if (_phoneShareServer.Active && (nowSeconds - _phoneShareStartedAt > 900.0 || !_settings.PhoneShare))
		{
			bool shareCodeExpired = nowSeconds - _phoneShareStartedAt > 900.0;
			StopPhoneShare();
			if (shareCodeExpired)
			{
				ShowNotification(GlimbarLocalization.Translate("Send to phone"), GlimbarLocalization.Translate("The code expired after 15 minutes."), null, 0f, NoticeGlyph.Phone);
			}
		}
		PhoneDrawerWidget? drawer = _phoneDrawer;
		if (drawer == null)
		{
			return;
		}
		if (!_phoneShareServer.Active && DemoMode != "phone")
		{
			if (drawer.IsOpen())
			{
				drawer.Close();
			}
			ClosePhoneDrawer();
			return;
		}
		var previous = _phoneViewSnapshot;
		var state = GetPhoneViewState();
		var shelf = _shelfItemsSnapshot;
		if (state != previous.State || shelf != previous.Shelf)
		{
			_phoneViewSnapshot = new PhoneViewSnapshot(state, shelf);
			drawer.RequestRender();
		}
	}

	private void ClosePhoneDrawer()
	{
		_phoneShelfWindow?.ReleaseOpenHold();
		_phoneShelfWindow = null;
	}
}
