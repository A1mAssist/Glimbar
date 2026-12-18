using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Services;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private IdleFaceKind IdleFaceKind => global::Glimbar.Core.Widgets.Data.IdleFaceCatalog.ParseFaceKind(_settings.IdleShows);

	private IdleShow GetIdleShow(double nowSeconds)
	{
		IdleFaceKind idleFaceKind = IdleFaceKind;
		return new IdleShow(
			idleFaceKind,
			IdleFaceCatalog.ParsePetKind(_settings.IdlePet),
			default,
			PetCatalog.NormalizeName(_settings.IdlePetName),
			PetCatalog.NormalizeColorKey(_settings.IdlePetColor));
	}

	private bool ShouldShowIdleFace(IslandWindow window)
	{
		if (!window.IsHidden && window.PanelController.Mode == IslandMode.Idle && window.PanelController.CurrentLiveActivity == LiveActivity.None)
		{
			return !_focusTimer.IsActive();
		}
		return false;
	}

	private bool HasVisibleIdleFace()
	{
		foreach (var window in _islandWindows)
			if (ShouldShowIdleFace(window)) return true;
		return false;
	}

	private readonly record struct IdleFaceReading(IdleShow Show, PrivacySnapshot Privacy, CultureInfo Culture)
	{
		public DateTime Date { get; init; }
		public string? Time { get; init; }
		public (bool Available, double Temperature, WeatherIcon Icon) Weather { get; init; }
		public (bool Present, int Percent, bool Charging) Battery { get; init; }
		public (float Cpu, float? Temperature, float Memory) Stats { get; init; }
		public IReadOnlyList<CalendarEvent>? Events { get; init; }
	}

	private IdleFaceReading? _lastIdleFace;
	private double _nextIdleFaceTextRefreshAt;
	private bool _notificationHudWasVisible;

	private void UpdateIdleFaceText(double nowSeconds)
	{
		IdleFaceKind idleFaceKind = IdleFaceKind;
		if (idleFaceKind == IdleFaceKind.Empty || !HasVisibleIdleFace())
		{
			_lastIdleFace = null;
			_nextIdleFaceTextRefreshAt = 0;
			return;
		}
		if (idleFaceKind is not (IdleFaceKind.Pet or IdleFaceKind.Computer) && _lastIdleFace.HasValue && nowSeconds < _nextIdleFaceTextRefreshAt)
		{
			return;
		}
		_nextIdleFaceTextRefreshAt = nowSeconds + 1.0;
		var reading = ReadIdleFace(nowSeconds, DateTimeOffset.Now);
		bool sharedChanged = _lastIdleFace != reading;
		_lastIdleFace = reading;
		if (idleFaceKind == IdleFaceKind.Pet)
		{
			foreach (IslandWindow item in _islandWindows)
			{
				if (!ShouldShowIdleFace(item)) continue;
				item.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settings.IdlePet));
				PetPose pose = item.PetSession!.Update(nowSeconds, !item.Renderer.ReduceMotion);
				if (sharedChanged || pose != item.LastPetPose)
				{
					item.LastPetPose = pose;
					item.NeedsRedraw = true;
				}
			}
			return;
		}
		if (!sharedChanged) return;
		foreach (IslandWindow item in _islandWindows)
		{
			if (ShouldShowIdleFace(item))
			{
				item.NeedsRedraw = true;
			}
		}
	}

	private bool IsIdleFaceTextDue(double nowSeconds)
	{
		if (!_lastIdleFace.HasValue || nowSeconds < _nextIdleFaceTextRefreshAt)
			return false;
		IdleFaceKind idleFaceKind = IdleFaceKind;
		return idleFaceKind is not (IdleFaceKind.Empty or IdleFaceKind.Pet or IdleFaceKind.Computer) &&
			HasVisibleIdleFace();
	}

	private IdleFaceReading ReadIdleFace(double nowSeconds, DateTimeOffset now)
	{
		var reading = new IdleFaceReading(GetIdleShow(nowSeconds),
			_settings.ShowPrivacyIndicator ? _privacyConsentMonitor.Snapshot : PrivacySnapshot.None, CultureInfo.CurrentCulture);
		switch (reading.Show.Face)
		{
			case IdleFaceKind.Pet:
				return reading;
			case IdleFaceKind.Date:
				return reading with { Date = now.Date };
			case IdleFaceKind.Weather:
			case IdleFaceKind.TimeWeather:
				var weather = _weatherService.WeatherSnapshot;
				return reading with
				{
					Time = reading.Show.Face == IdleFaceKind.TimeWeather ? TimeFormatSetting.FormatTime(now) : null,
					Weather = (weather.HasData, Math.Round(weather.Temperature), weather.GetIconAt(now))
				};
			case IdleFaceKind.Battery:
				var power = _powerStatusMonitor.Snapshot;
				return reading with
				{
					Time = power.HasBattery ? null : TimeFormatSetting.FormatTime(now),
					Battery = (power.HasBattery, power.Percent, power.IsCharging)
				};
			case IdleFaceKind.Computer:
				var stats = _systemStatsReader.Current;
				return reading with { Stats = (MathF.Round(stats.Cpu, MidpointRounding.AwayFromZero), stats.CpuTemp,
					MathF.Round(stats.Memory, MidpointRounding.AwayFromZero)) };
			case IdleFaceKind.NextEvent:
				return reading with { Date = now.Date, Time = TimeFormatSetting.FormatTime(now),
					Events = _calendarSubscriptionService.GetUpcomingEvents(now, 2, _lastIdleFace?.Events) };
			default:
				return reading with { Time = TimeFormatSetting.FormatTime(now) };
		}
	}

	private void UpdateIdleMediaState(MediaSnapshot snapshot, double nowSeconds)
	{
		bool mediaPaused = snapshot.HasSession && !snapshot.IsPlaying;
		if (!mediaPaused)
		{
			_idleMediaStartedAt = -1.0;
		}
		else if (_idleMediaStartedAt < 0.0)
		{
			_idleMediaStartedAt = nowSeconds;
		}
		bool shouldAnimate = global::Glimbar.Core.Widgets.Data.IdleFaceCatalog.ShouldAnimate(IdleFaceKind, snapshot.HasSession, snapshot.IsPlaying, mediaPaused ? (nowSeconds - _idleMediaStartedAt) : 0.0);
		foreach (var window in _islandWindows)
			window.PanelController.SetAnimateIdleFace(shouldAnimate);
	}

	private uint GetIdleMediaDelayMs(double nowSeconds)
	{
		if (_idleMediaStartedAt < 0.0 || IdleFaceKind == IdleFaceKind.Empty)
		{
			return uint.MaxValue;
		}
		double secondsRemaining = _idleMediaStartedAt + 2.0 - nowSeconds;
		if (!(secondsRemaining <= 0.0))
		{
			return (uint)Math.Ceiling(secondsRemaining * 1000.0);
		}
		return uint.MaxValue;
	}

	private uint GetIdleFrameDelayMs(double nowSeconds)
	{
		if (IdleFaceKind == IdleFaceKind.Empty || !HasVisibleIdleFace())
		{
			return uint.MaxValue;
		}
		if (IdleFaceKind != IdleFaceKind.Pet)
		{
			return 1000u;
		}
		uint delay = uint.MaxValue;
		foreach (IslandWindow window in _islandWindows)
		{
			if (ShouldShowIdleFace(window) && window.PetSession is { } session)
				delay = Math.Min(delay, session.FrameIntervalMs(nowSeconds, !window.Renderer.ReduceMotion));
		}
		return delay;
	}
}
