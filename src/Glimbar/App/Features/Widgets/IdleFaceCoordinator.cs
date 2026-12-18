using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.App.Runtime;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Diagnostics;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Widgets;

internal sealed class IdleFaceCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
	private readonly WeatherService _weatherService;
	private readonly PowerCoordinator _power;
	private readonly CalendarSubscriptionService _calendarSubscriptionService;
	// Built after this coordinator; idle-face rendering only runs once the frame loop starts.
	private SystemStatsCoordinator _systemStats = null!;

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
	private double _idleMediaStartedAt = -1.0;

	internal IdleFaceCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		PrivacyConsentMonitor privacyConsentMonitor,
		WeatherService weatherService,
		PowerCoordinator power,
		CalendarSubscriptionService calendarSubscriptionService)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_privacyConsentMonitor = privacyConsentMonitor;
		_weatherService = weatherService;
		_power = power;
		_calendarSubscriptionService = calendarSubscriptionService;
	}

	internal void AttachCollaborators(SystemStatsCoordinator systemStats) => _systemStats = systemStats;

	internal IdleFaceKind Kind => IdleFaceCatalog.ParseFaceKind(_settingsStore.Current.IdleShows);

	internal bool ShouldShow(IslandWindow window)
	{
		return !window.IsHidden && window.PanelController.Mode == IslandMode.Idle;
	}

	internal bool HasVisible()
	{
		foreach (var window in _islandWindows)
			if (ShouldShow(window)) return true;
		return false;
	}

	internal void UpdateText(double nowSeconds)
	{
		IdleFaceKind idleFaceKind = Kind;
		if (idleFaceKind == IdleFaceKind.Empty || !HasVisible())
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
				if (!ShouldShow(item)) continue;
				item.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settingsStore.Current.IdlePet));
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
			if (ShouldShow(item))
				item.NeedsRedraw = true;
		}
	}

	internal bool IsTextDue(double nowSeconds)
	{
		if (!_lastIdleFace.HasValue || nowSeconds < _nextIdleFaceTextRefreshAt)
			return false;
		IdleFaceKind idleFaceKind = Kind;
		return idleFaceKind is not (IdleFaceKind.Empty or IdleFaceKind.Pet or IdleFaceKind.Computer) &&
			HasVisible();
	}

	private IdleFaceReading ReadIdleFace(double nowSeconds, DateTimeOffset now)
	{
		var reading = new IdleFaceReading(GetIdleShow(nowSeconds),
			_settingsStore.Current.ShowPrivacyIndicator ? _privacyConsentMonitor.Snapshot : PrivacySnapshot.None, CultureInfo.CurrentCulture);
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
				var power = _power.Snapshot;
				return reading with
				{
					Time = power.HasBattery ? null : TimeFormatSetting.FormatTime(now),
					Battery = (power.HasBattery, power.Percent, power.IsCharging)
				};
			case IdleFaceKind.Computer:
				var stats = _systemStats.Current;
				return reading with { Stats = (MathF.Round(stats.Cpu, MidpointRounding.AwayFromZero), stats.CpuTemp,
					MathF.Round(stats.Memory, MidpointRounding.AwayFromZero)) };
			case IdleFaceKind.NextEvent:
				return reading with { Date = now.Date, Time = TimeFormatSetting.FormatTime(now),
					Events = _calendarSubscriptionService.GetUpcomingEvents(now, 2, _lastIdleFace?.Events) };
			default:
				return reading with { Time = TimeFormatSetting.FormatTime(now) };
		}
	}

	private IdleShow GetIdleShow(double nowSeconds)
	{
		var settings = _settingsStore.Current;
		return new IdleShow(
			Kind,
			IdleFaceCatalog.ParsePetKind(settings.IdlePet),
			default,
			PetCatalog.NormalizeName(settings.IdlePetName),
			PetCatalog.NormalizeColorKey(settings.IdlePetColor));
	}

	internal void UpdateMediaState(MediaSnapshot snapshot, double nowSeconds)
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
		bool shouldAnimate = IdleFaceCatalog.ShouldAnimate(Kind, snapshot.HasSession, snapshot.IsPlaying, mediaPaused ? (nowSeconds - _idleMediaStartedAt) : 0.0);
		foreach (var window in _islandWindows)
			window.PanelController.SetAnimateIdleFace(shouldAnimate);
	}

	internal uint GetMediaDelayMs(double nowSeconds)
	{
		if (_idleMediaStartedAt < 0.0 || Kind == IdleFaceKind.Empty)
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

	internal uint GetFrameDelayMs(double nowSeconds)
	{
		if (Kind == IdleFaceKind.Empty || !HasVisible())
		{
			return uint.MaxValue;
		}
		if (Kind != IdleFaceKind.Pet)
		{
			return 1000u;
		}
		uint delay = uint.MaxValue;
		foreach (IslandWindow window in _islandWindows)
		{
			if (ShouldShow(window) && window.PetSession is { } session)
				delay = Math.Min(delay, session.FrameIntervalMs(nowSeconds, !window.Renderer.ReduceMotion));
		}
		return delay;
	}

	internal void UpdateNotificationHud(bool notificationVisible, double nowSeconds)
	{
		if (_notificationHudWasVisible && !notificationVisible && Kind == IdleFaceKind.Pet)
		{
			foreach (IslandWindow window in _islandWindows)
				if (window.PetSession is not null)
					window.NotifyPet(nowSeconds);
		}
		_notificationHudWasVisible = notificationVisible;
	}
}
