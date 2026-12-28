using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.App.Runtime;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Diagnostics;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Common;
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
		public (float? Cpu, float? Temperature, float? Memory) Stats { get; init; }
		public IReadOnlyList<CalendarEvent>? Events { get; init; }
	}

	private IdleFaceReading? _lastIdleFace;
	private double _nextIdleFaceTextRefreshAt;
	private HudKind? _visibleHud;
	private PetEffect _pendingEffect;
	private double _reactUntil;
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
		for (int i = 0; i < _islandWindows.Count; i++)
			if (ShouldShow(_islandWindows[i])) return true;
		return false;
	}

	internal void TickPets(double nowSeconds)
	{
		if (Kind != IdleFaceKind.Pet)
		{
			_pendingEffect = PetEffect.None;
			return;
		}
		bool reacted = false;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			if (!ShouldShow(window)) continue;
			window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settingsStore.Current.IdlePet));
			if (_pendingEffect != PetEffect.None && _visibleHud == null && nowSeconds <= _reactUntil && !window.Renderer.ReduceMotion)
			{
				window.NotifyPet(nowSeconds, _pendingEffect);
				reacted = true;
			}
			PetPose key = window.PetSession!.Update(nowSeconds, !window.Renderer.ReduceMotion).VisualKey();
			if (key == window.LastPetPose) continue;
			window.LastPetPose = key;
			window.NeedsRedraw = true;
		}
		if (reacted || nowSeconds > _reactUntil) _pendingEffect = PetEffect.None;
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
				if (stats == StatsSnapshot.Empty) return reading;
				return reading with { Stats = (stats.CpuAvailable ? MathF.Round(stats.Cpu, MidpointRounding.AwayFromZero) : null,
					stats.CpuTemp, stats.MemoryAvailable ? MathF.Round(stats.Memory, MidpointRounding.AwayFromZero) : null) };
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
		for (int i = 0; i < _islandWindows.Count; i++)
			_islandWindows[i].PanelController.SetAnimateIdleFace(shouldAnimate);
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
		var kind = Kind;
		if (kind == IdleFaceKind.Empty || !HasVisible())
			return uint.MaxValue;
		if (kind != IdleFaceKind.Pet)
			return kind != IdleFaceKind.Computer && _lastIdleFace.HasValue
				? FrameScheduling.LimitDelay(1000u, _nextIdleFaceTextRefreshAt - nowSeconds) : 1000u;
		uint delay = uint.MaxValue;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var window = _islandWindows[i];
			if (ShouldShow(window) && window.PetSession is { } session)
				delay = Math.Min(delay, session.FrameIntervalMs(nowSeconds, !window.Renderer.ReduceMotion));
		}
		return delay;
	}

	internal void TaskCompleted(double nowSeconds)
	{
		_pendingEffect = PetEffect.Completed;
		_reactUntil = nowSeconds + 15;
	}

	internal static PetEffect ReactionFor(HudKind? kind) => kind switch
	{
		HudKind.DeviceConnected or HudKind.DeviceDisconnected or HudKind.UsbDevice
			or HudKind.Charging or HudKind.Unplugged => PetEffect.Device,
		HudKind.TimerDone or HudKind.DownloadDone => PetEffect.Completed,
		HudKind.Notification => PetEffect.AlertMark,
		_ => PetEffect.None
	};

	internal void UpdatePetHud(HudKind? visibleHud, double nowSeconds)
	{
		if (_visibleHud == visibleHud) return;
		// The HUD occupies the pet's space. Start the reaction once the island returns to idle.
		var effect = ReactionFor(_visibleHud);
		_visibleHud = visibleHud;
		if (effect != PetEffect.None && !(_pendingEffect == PetEffect.Completed && effect == PetEffect.AlertMark))
		{
			_pendingEffect = effect;
			_reactUntil = nowSeconds + 8;
		}
	}
}
