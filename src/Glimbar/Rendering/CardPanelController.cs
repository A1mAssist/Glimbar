using System;
using System.Linq;
using Glimbar.Core.Activities;
using Glimbar.Core.Common;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Rendering;

public sealed class CardPanelController
{
	public static readonly CardPanel[] TabOrder =
	{
		CardPanel.Media,
		CardPanel.Notifications,
		CardPanel.Agents,
		CardPanel.Shelf,
		CardPanel.Clipboard,
		CardPanel.Widgets,
		CardPanel.Controls,
		CardPanel.Proxy,
		CardPanel.Launcher,
		CardPanel.Tiles,
		CardPanel.Call,
		CardPanel.Activities
	};

	private readonly IslandMetrics _metrics;

	internal IslandMetrics? CompactOverride { get; private set; }
	internal IslandMetrics CompactMetrics => CompactOverride ?? _metrics;

	private float _overlayStripWidth;

	private readonly TwoAxisSpring _panelBoundsSpring;

	private readonly SpringState _companionSeparation = new(SpringSpec.FromResponse(0.3f, 0.76f));
	private readonly SpringState _compactSpan = new(SpringSpec.Default);

	private readonly SpringState _topOffsetSpring;

	private readonly SpringState _expandedProgressSpring;

	private readonly SpringState _slimProgressSpring;

	private readonly SpringState _hudProgressSpring;

	private readonly TwoAxisSpring _compactArtAnchorSpring;

	private readonly SpringState _compactArtSizeSpring;

	private readonly SpringState _compactArtRadiusSpring;

	private readonly SpringState _attentionPulseSpring;

	private readonly SpringState _panelSwitchProgressSpring;

	private readonly SpringState _presenceSpring;

	private bool _snapOccluded;

	private bool _reduceMotion;

	private bool _openRequested;

	private bool _covered;

	private bool _hudVisible;

	private HudKind _hudKind;

	internal float InputSwitchWidth { get; private set; }

	private bool _forceSlim;

	private bool _suppressCompactLayer;

	private bool _fullscreenHudOnly;

	private bool _holdHiddenCollapse;

	private SpringVector _heldCollapseTarget;

	private bool _unfoldExpandedReveal;

	private CardPanel _pendingPanel;

	private bool _panelSwitchPending;

	private bool _restoreMediaPanelAfterCollapse;

	public IslandMode Mode { get; private set; }

	public bool HasMediaSession { get; private set; }

	public bool IsMediaPlaying => _mediaPlaying;

	public bool AnimateIdleFace { get; private set; }

	public bool FocusTimerActive { get; private set; }

	public bool OverlayActive { get; private set; }

	internal ActivitySlotCoordinator ActivitySlots { get; } = new();
	internal bool ActivityManagerEnabled { get; private set; } = true;
	private bool HasMultipleActivities => ActivitySlots.Activities.Count >= 2;
	private bool _liveCall;
	private bool _liveRecording;
	private bool _liveAgent;
	private float? _compactAgentWidth;
	private (float Width, double Since) _agentWidthRequest;
	private bool _liveExport;
	private bool _liveDownload;

	public IslandActivity PrimaryActivity { get; private set; }

	public IslandActivity CompanionActivity { get; private set; }

	public int ActivityRevision { get; private set; }

	public CardPanel CurrentPanel { get; private set; }

	public bool OpenLastPanel { get; set; } = true;

	public CardPanel LastPanel { get; set; }

	private bool _preservePanelSelectionOnExpansion;

	private MaximizedIslandMode _maximizedWindowMode = MaximizedIslandMode.Slim;

	public MaximizedIslandMode MaximizedWindowMode
	{
		get => _maximizedWindowMode;
		set
		{
			if (_maximizedWindowMode == value) return;
			_maximizedWindowMode = value;
			RecomputeMode();
		}
	}

	public bool IsCovered => _covered;

	private bool _hiddenUntilHover;

	private bool _showMediaWhenHidden;

	private bool _mediaPlaying;

	private float? _idleWidthOverride;

	private bool _titleInPill;

	private float? _compactMediaTitleWidth;

	public bool AllowExpansionWithoutMedia { get; set; } = true;

	public bool ShelfEnabled { get; set; } = true;

	public bool ClipboardEnabled { get; set; } = true;

	public bool CameraEnabled { get; set; } = true;

	public bool PhoneShareEnabled { get; set; } = true;

	public bool ControlsEnabled { get; set; } = true;

	public bool LauncherEnabled { get; set; } = true;

	public bool NotificationsEnabled { get; set; } = true;

	public bool AgentsEnabled { get; set; }

	public bool ProxyEnabled { get; set; }

	public bool TilesEnabled { get; private set; }

	private bool _isNotchShape;

	private float? _topGapOverride;

	private bool _sidePlacement;

	private float _cornerRoundness = 1f;

	private const float RevealVisibilityThreshold = 0.02f;

	public SpringVector LastExpandedSize { get; private set; }

	internal SpringVector PanelLayoutSize => Mode == IslandMode.Expanded ? _panelBoundsSpring.Target : LastExpandedSize;

	public bool ReduceMotion
	{
		get => _reduceMotion;
		set
		{
			if (_reduceMotion == value)
				return;
			_reduceMotion = value;
			if (value) SnapCompanion();
			if (value && !_presenceSpring.IsSettled)
				_presenceSpring.SnapTo(_presenceSpring.Target);
		}
	}

	public bool ShowTickerStrip { get; private set; }

	private readonly CaptureSelectionController _captureSelection = new();

	public CaptureKind? ActiveCaptureKind => _captureSelection.ActiveKind;

	public bool CaptureGridView => _captureSelection.GridView;

	public int SelectedCaptureIndex => _captureSelection.SelectedIndex;

	public int ShelfRowCount { get; private set; }

	private int _widgetColumnCount = 2;
	public int WidgetColumnCount => Mode == IslandMode.Expanded && StatsDetailsOpen ? 2 : _widgetColumnCount;
	internal bool StatsDetailsOpen { get; private set; }

	public float AnimationSpeedMultiplier { get; set; } = 1f;

	public CardPanelController(IslandMetrics metrics)
	{
		_metrics = metrics;
		_overlayStripWidth = metrics.OverlayWidth;
		InputSwitchWidth = metrics.HudWidth;
		_panelBoundsSpring = new TwoAxisSpring(SpringSpec.Default, new SpringVector(_metrics.IdleWidth, _metrics.IdleHeight));
		_topOffsetSpring = new SpringState(SpringSpec.Default, _metrics.TopOffset);
		_expandedProgressSpring = new SpringState(SpringSpec.Fade);
		_slimProgressSpring = new SpringState(SpringSpec.Fade);
		_hudProgressSpring = new SpringState(SpringSpec.Fade);
		_compactArtAnchorSpring = new TwoAxisSpring(SpringSpec.Default, CardPanelSpringTargets.CompactArtAnchor(_metrics, _sidePlacement, CompactArtworkInset));
		_compactArtSizeSpring = new SpringState(SpringSpec.Default, _metrics.CompactArtSize);
		_compactArtRadiusSpring = new SpringState(SpringSpec.Default, _metrics.CompactArtRadius);
		_attentionPulseSpring = new SpringState(SpringSpec.FromResponse(0.25f, 0.5f), 1f);
		_panelSwitchProgressSpring = new SpringState(SpringSpec.FromResponse(0.22f, 1f), 1f);
		_presenceSpring = new SpringState(SpringSpec.Fade, 1f);
	}

	public bool IsIdleFaceVisible => CardPanelModeRules.IsIdleFaceVisible(CreateModeState());

	private CardPanelModeState CreateModeState()
	{
		return new CardPanelModeState(
			ForceSlim: _forceSlim,
			OpenRequested: _openRequested,
			HudVisible: _hudVisible,
			HudKind: _hudKind,
			Covered: _covered,
			HiddenUntilHover: _hiddenUntilHover,
			MaximizedWindowMode: MaximizedWindowMode,
			HasMediaSession: HasMediaSession,
			AnimateIdleFace: AnimateIdleFace,
			PrimaryActivity: PrimaryActivity,
			CompanionActivity: CompanionActivity,
			OverlayActive: OverlayActive,
			AllowExpansionWithoutMedia: CanExpand,
			ShowMediaWhenHidden: _showMediaWhenHidden,
			MediaPlaying: _mediaPlaying,
			FullscreenHudOnly: _fullscreenHudOnly);
	}

	private CardPanel ResolvePanelForExpansion()
	{
		if (!OpenLastPanel || !IsPanelAvailable(LastPanel))
		{
			if (!HasMediaSession)
			{
				return CardPanel.Widgets;
			}
			return CardPanel.Media;
		}
		return LastPanel;
	}

	public bool HiddenUntilHover => _hiddenUntilHover;

	public void SetHiddenUntilHover(bool enabled)
	{
		if (_hiddenUntilHover != enabled)
		{
			_hiddenUntilHover = enabled;
			RecomputeMode();
		}
	}

	public void SetFullscreenHudOnly(bool enabled)
	{
		if (_fullscreenHudOnly != enabled)
		{
			_fullscreenHudOnly = enabled;
			RecomputeMode();
		}
	}

	public void SetShowMediaWhenHidden(bool enabled)
	{
		if (_showMediaWhenHidden != enabled)
		{
			_showMediaWhenHidden = enabled;
			RecomputeMode();
		}
	}

	public void SetMediaPlaying(bool playing)
	{
		if (_mediaPlaying != playing)
		{
			_mediaPlaying = playing;
			RecomputeMode();
		}
	}

	public float IdleWidth => CompactOverride is { } housing
		? MathF.Max(housing.IdleWidth, _idleWidthOverride.GetValueOrDefault())
		: _idleWidthOverride ?? _metrics.IdleWidth;

	internal void SetIdleFace(string key)
	{
		var face = IdleFaceCatalog.ParseFaceKind(key);
		SetIdleWidth(face == IdleFaceKind.Empty ? null : IdleFaceCatalog.GetMinWidth(face, _metrics.IdleWidth));
	}

	public void SetIdleWidth(float? width)
	{
		if (_idleWidthOverride != width)
		{
			_idleWidthOverride = width;
			if (Mode == IslandMode.Idle)
			{
				_panelBoundsSpring.SetTarget(CardPanelSpringTargets.Idle(CompactMetrics, IdleWidth, _sidePlacement));
			}
		}
	}

	public bool TitleInPill => _titleInPill;

	// Keep the measurement when switching between the menu and the standard island; only the floor changes.
	public float CompactMediaTitleWidth => Math.Clamp(_compactMediaTitleWidth ?? _metrics.CompactTitleWidth,
		MathF.Min(CompactMetrics.CompactWidth, _metrics.CompactTitleWidth), _metrics.CompactTitleWidth);

	public void SetTitleInPill(bool enabled)
	{
		if (_titleInPill != enabled)
		{
			_titleInPill = enabled;
			RecomputeMode();
		}
	}

	public bool SetCompactMediaTitleWidth(float width)
	{
		if (!float.IsFinite(width)) return false;
		float previous = CompactMediaTitleWidth;
		_compactMediaTitleWidth = width;
		if (MathF.Abs(previous - CompactMediaTitleWidth) < 0.01f) return false;
		if (Mode == IslandMode.Compact)
		{
			ApplyCompactBoundsTarget();
		}
		return true;
	}

	internal bool SetCompactAgentWidth(float width, double nowSeconds)
	{
		if (_agentWidthRequest.Width != width) _agentWidthRequest = (width, nowSeconds);
		if (_compactAgentWidth == width) return false;
		bool visible = Mode == IslandMode.Compact && PrimaryActivity == IslandActivity.Agent && !_sidePlacement;
		// Grow immediately; a short gap between tools or sessions shouldn't squeeze the pill twice.
		if (visible && !ReduceMotion && width < _compactAgentWidth && nowSeconds - _agentWidthRequest.Since < 0.25)
			return false;
		_compactAgentWidth = width;
		if (visible) ApplyCompactBoundsTarget();
		return visible;
	}

	private void ApplyCompactBoundsTarget()
	{
		SpringVector target = GetCompactSpringVector();
		if (_panelBoundsSpring.Target == target) return;
		_panelBoundsSpring.SetTarget(target);
		if (PrimaryActivity == IslandActivity.Agent && ReduceMotion)
			_panelBoundsSpring.SnapX(target.X);
		else if (PrimaryActivity == IslandActivity.Media && _titleInPill)
		{
			// The hug width is the label's measured width, not a transition: take it at once
			// so a new title and artist show on the same frame instead of waiting for the
			// spring to grow enough room for them. Mode transitions keep their spring.
			_panelBoundsSpring.SnapX(target.X);
		}
	}

	public bool IsPanelAvailable(CardPanel panel)
	{
		return panel switch
		{
			CardPanel.Media => HasMediaSession,
			CardPanel.Shelf => ShelfEnabled,
			CardPanel.Clipboard => ClipboardEnabled,
			CardPanel.Call => CameraEnabled,
			CardPanel.Phone => false,
			CardPanel.Controls => ControlsEnabled,
			CardPanel.Launcher => LauncherEnabled,
			CardPanel.Notifications => NotificationsEnabled,
			CardPanel.Agents => AgentsEnabled,
			CardPanel.Activities => ActivityManagerEnabled && HasMultipleActivities,
			CardPanel.Proxy => ProxyEnabled,
			CardPanel.Tiles => TilesEnabled,
			_ => true,
		};
	}

	public void SetTilesEnabled(bool enabled)
	{
		if (TilesEnabled != enabled)
		{
			TilesEnabled = enabled;
			if (!enabled && CurrentPanel == CardPanel.Tiles)
			{
				SwitchPanel(CardPanel.Widgets);
			}
		}
	}

	private void SwitchPanel(CardPanel panel)
	{
		if (CurrentPanel != panel)
		{
			StatsDetailsOpen = false;
			CurrentPanel = panel;
			if (Mode == IslandMode.Expanded)
			{
				_panelBoundsSpring.SetTarget(ExpandedPanelSize(panel));
			}
		}
	}

	public SpringVector PanelSize => _panelBoundsSpring.Position;

	public float Width => _panelBoundsSpring.Position.X;

	public float Height => _panelBoundsSpring.Position.Y;

	public float TopOffset => _topOffsetSpring.Position;

	public bool IsNotchShape => _isNotchShape;

	public void SetNotchShape(bool enabled)
	{
		if (_isNotchShape != enabled)
		{
			_isNotchShape = enabled;
			ApplyMode(Mode);
		}
	}

	public float TopGap => _topGapOverride ?? _metrics.TopOffset;

	internal float CompactTopGap => CompactOverride?.TopOffset ?? TopGap;

	internal void SetCompactMetrics(IslandMetrics? metrics)
	{
		if (ReferenceEquals(metrics, CompactOverride)) return;
		CompactOverride = metrics;
		if (IsCompactClosedMode(Mode)) ApplyMode(Mode);
	}

	public void SetTopGap(float gap)
	{
		float clampedGap = Math.Max(0f, gap);
		if (_topGapOverride != clampedGap)
		{
			_topGapOverride = clampedGap;
			ApplyMode(Mode);
		}
	}

	public bool IsSidePlacement => _sidePlacement;

	public void SetSidePlacement(bool enabled)
	{
		if (_sidePlacement != enabled)
		{
			_sidePlacement = enabled;
			ApplyMode(Mode);
		}
	}

	public float CornerRoundness => _cornerRoundness;

	public void SetCornerRoundness(float roundness)
	{
		if (_cornerRoundness != roundness)
		{
			_cornerRoundness = roundness;
			if (Mode != IslandMode.Expanded)
			{
				ResetCompactArtAnimators();
			}
		}
	}

	public float CornerRadius
	{
		get
		{
			float diameter = MathF.Min(Width, Height);
			if (_isNotchShape && CompactOverride != null) diameter = MathF.Min(diameter, 20f);
			return RevealGeometry.ComputeReveal(diameter, Expansion, _metrics.ExpandedRadius, false, CornerRoundness);
		}
	}

	public float Expansion => Math.Clamp(_expandedProgressSpring.Position, 0f, 1f);

	public float SlimProgress => Math.Clamp(_slimProgressSpring.Position, 0f, 1f);

	public float HudProgress => Math.Clamp(_hudProgressSpring.Position, 0f, 1f);

	public bool UsesLargeHud => CardPanelModeRules.IsNotificationSizedHud(_hudKind)
			|| _hudKind == HudKind.Reminder;

	public float CompactOpacity => _suppressCompactLayer
		? 0f
		: (1f - Math.Clamp(Expansion / 0.3f, 0f, 1f)) * (1f - SlimProgress) * (1f - HudProgress);

	public float ExpandedOpacity => _holdHiddenCollapse || _unfoldExpandedReveal
		? 1f
		: Math.Clamp((Expansion - 0.3f) / 0.5f, 0f, 1f) * Math.Clamp(_panelSwitchProgressSpring.Position, 0f, 1f);

	public bool IsHiddenCollapseAnimating => _holdHiddenCollapse;

	public bool IsExpandedRevealAnimating => _unfoldExpandedReveal;

	public SpringVector ArtworkAnchor => _compactArtAnchorSpring.Position;

	public float ArtworkSize => _compactArtSizeSpring.Position;

	public float ArtworkRadius => _compactArtRadiusSpring.Position;

	public float PulseScale => _attentionPulseSpring.Position;

	internal float CompanionDiameter => _sidePlacement ? _metrics.SideCompactWidth : CompactMetrics.CompactHeight;
	internal float CompanionTravel => CompanionDiameter + 5f;
	internal float CompanionSeparation => MathF.Max(0f, _companionSeparation.Position);
	internal float CompactSpan => _compactSpan.Position * PulseScale;
	private float TargetSpan => _sidePlacement ? _panelBoundsSpring.Target.Y : _panelBoundsSpring.Target.X;
	private float CompanionTarget => Mode == IslandMode.Compact && CompanionActivity != IslandActivity.None ? CompanionTravel : 0f;

	public bool IsAnimating => !_panelBoundsSpring.IsSettled || !_topOffsetSpring.IsSettled ||
		!_companionSeparation.IsSettled || _companionSeparation.Target != CompanionTarget || !_compactSpan.IsSettled ||
		!_expandedProgressSpring.IsSettled || !_slimProgressSpring.IsSettled || !_hudProgressSpring.IsSettled ||
		!_compactArtAnchorSpring.IsSettled || !_compactArtSizeSpring.IsSettled || !_compactArtRadiusSpring.IsSettled ||
		!_attentionPulseSpring.IsSettled || !_panelSwitchProgressSpring.IsSettled ||
		_captureSelection.IsAnimating || !_presenceSpring.IsSettled;

	// 1 is fully present; 0 is tucked away. Used only when Windows' snap flyout covers the
	// island, so all other hide paths keep their instant behaviour.
	public float Presence
	{
		get
		{
			float position = Math.Clamp(_presenceSpring.Position, 0f, 1f);
			return position * position * (3f - 2f * position);
		}
	}

	public bool IsFullyReceded => _snapOccluded && _presenceSpring.IsSettled;

	public void SetSnapOccluded(bool occluded)
	{
		if (_snapOccluded == occluded)
			return;
		_snapOccluded = occluded;
		float target = occluded ? 0f : 1f;
		if (_reduceMotion)
			_presenceSpring.SnapTo(target);
		else
			_presenceSpring.SetTarget(target);
	}

	public void SnapPresence(float value) => _presenceSpring.SnapTo(value);

	public bool IsFadingOutPanel => (Mode is IslandMode.Idle or IslandMode.Compact or IslandMode.Slim or IslandMode.Hidden)
		&& ExpandedOpacity > 0.001f;

	public bool IsCollapsingNonMediaPanel => Mode != IslandMode.Expanded && CurrentPanel != CardPanel.Media && Expansion >= RevealVisibilityThreshold;

	private static bool IsCompactClosedMode(IslandMode mode) => mode is IslandMode.Compact or IslandMode.Idle;

	public bool CanExpand => HasMediaSession || AllowExpansionWithoutMedia;

	public bool SetMediaSessionAvailable(bool available)
	{
		if (HasMediaSession == available)
		{
			return false;
		}
		HasMediaSession = available;
		ActivitySlots.SetActive(IslandActivity.Media, available);
		if (!available && CurrentPanel == CardPanel.Media && AllowExpansionWithoutMedia)
		{
			SwitchPanel(CardPanel.Widgets);
		}
		if (available && Mode != IslandMode.Expanded)
		{
			if (Expansion < 0.02f)
			{
				SwitchPanel(CardPanel.Media);
			}
			else
			{
				_restoreMediaPanelAfterCollapse = true;
			}
		}
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	public void SetAnimateIdleFace(bool enabled)
	{
		if (AnimateIdleFace != enabled)
		{
			AnimateIdleFace = enabled;
			RecomputeMode();
		}
	}

	public bool SetFocusTimerActive(bool active)
	{
		if (FocusTimerActive == active)
			return false;
		FocusTimerActive = active;
		ActivitySlots.SetActive(IslandActivity.FocusTimer, active);
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	public bool SetLiveActivities(bool call, bool recording, bool agent, bool export, bool download, bool prioritizeCall = false)
	{
		if (_liveCall == call && _liveRecording == recording && _liveAgent == agent &&
			_liveExport == export && _liveDownload == download && ActivitySlots.PrioritizeCall == prioritizeCall)
			return false;
		ActivitySlots.PrioritizeCall = prioritizeCall;
		_liveCall = call;
		_liveRecording = recording;
		_liveAgent = agent;
		_liveExport = export;
		_liveDownload = download;
		ActivitySlots.SetActive(IslandActivity.Download, download);
		ActivitySlots.SetActive(IslandActivity.Export, export);
		ActivitySlots.SetActive(IslandActivity.Agent, agent);
		ActivitySlots.SetActive(IslandActivity.Recording, recording);
		ActivitySlots.SetActive(IslandActivity.Call, call);
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	internal void SetActivityManagerEnabled(bool enabled)
	{
		if (ActivityManagerEnabled == enabled) return;
		ActivityManagerEnabled = enabled;
		RefreshActivitySlots();
	}

	internal bool HandleActivityAction(Hit hit)
	{
		if (Mode != IslandMode.Expanded || CurrentPanel != CardPanel.Activities || !IsPanelAvailable(CardPanel.Activities))
			return false;
		var activity = (IslandActivity)hit.Index;
		return ApplyActivityChange(hit.Kind switch
		{
			IslandHit.ActivitySwitch => ActivitySlots.Switch(activity),
			IslandHit.ActivityPin => ActivitySlots.Pin(activity),
			IslandHit.ActivityUnpin => ActivitySlots.Unpin(activity),
			IslandHit.ActivityHide => ActivitySlots.Dismiss(activity),
			IslandHit.ActivityRestore => ActivitySlots.Restore(activity),
			_ => false
		});
	}

	public bool SwapCompanion() => !_isNotchShape && ApplyActivityChange(ActivitySlots.SwapCompanion());

	public bool DismissActivity(IslandActivity activity) => HasMultipleActivities && ApplyActivityChange(ActivitySlots.Dismiss(activity));

	private bool ApplyActivityChange(bool changed)
	{
		if (!changed) return false;
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	private void RefreshActivitySlots()
	{
		// A lone hidden activity no longer has a Show button. Check after the whole update batch.
		if (ActivitySlots.Activities is [var remaining]) ActivitySlots.Restore(remaining);
		if (!IsPanelAvailable(CardPanel.Activities))
		{
			if (_panelSwitchPending && (_pendingPanel == CardPanel.Activities || CurrentPanel == CardPanel.Activities))
				CommitPanelSwitch();
			if (CurrentPanel == CardPanel.Activities)
			{
				_preservePanelSelectionOnExpansion = false;
				SwitchPanel(ResolvePanelForExpansion());
			}
		}
		else if (CurrentPanel == CardPanel.Activities && Mode == IslandMode.Expanded)
		{
			_panelBoundsSpring.SetTarget(ExpandedPanelSize(CurrentPanel));
		}
		ActivitySlots.Refresh(_openRequested);
		IslandActivity primary = ActivitySlots.Primary;
		IslandActivity companion = _isNotchShape ? IslandActivity.None : ActivitySlots.Companion;
		if (PrimaryActivity == primary && CompanionActivity == companion)
			return;
		PrimaryActivity = primary;
		CompanionActivity = companion;
		ActivityRevision++;
		if (Mode == IslandMode.Compact)
		{
			_panelBoundsSpring.SetTarget(GetCompactSpringVector());
			if (primary == IslandActivity.Media)
			{
				ResetCompactArtAnimators();
			}
		}
	}

	public void SetOpenRequested(bool requested)
	{
		if (_openRequested != requested)
		{
			_openRequested = requested;
			// Choose the closed mode from the new slots, including the all-hidden case.
			if (!requested) RefreshActivitySlots();
			RecomputeMode();
		}
	}

	public void SetCovered(bool covered)
	{
		if (_covered != covered)
		{
			_covered = covered;
			RecomputeMode();
		}
	}

	public void SetForceSlim(bool enabled)
	{
		if (_forceSlim != enabled)
		{
			_forceSlim = enabled;
			RecomputeMode();
		}
	}

	public void SetTickerStripVisible(bool visible)
	{
		if (ShowTickerStrip != visible)
		{
			ShowTickerStrip = visible;
			if (Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Widgets)
			{
				ApplyMode(IslandMode.Expanded);
			}
		}
	}

	public float CapturePosition => _captureSelection.Position;

	public int CaptureTargetIndex => _captureSelection.TargetIndex;

	public float CaptureScrollOffset => _captureSelection.ScrollOffset;

	public float CaptureScrollTarget => _captureSelection.ScrollTarget;

	public void OpenCaptures(CaptureKind kind)
	{
		bool wasClosed = _captureSelection.Open(kind);
		if (wasClosed && Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Launcher)
		{
			ApplyMode(IslandMode.Expanded);
		}
	}

	public void CloseCaptures()
	{
		if (_captureSelection.Close() && Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Launcher)
		{
			ApplyMode(IslandMode.Expanded);
		}
	}

	public void ToggleCaptureGrid()
	{
		_captureSelection.ToggleGrid();
	}

	public void SetCaptureTarget(int index, int count)
	{
		_captureSelection.SetTarget(index, count);
	}

	public void SetCaptureScrollTarget(float offset, float maxOffset)
	{
		_captureSelection.SetScrollTarget(offset, maxOffset);
	}

	public void ToggleCaptureSelection(int index)
	{
		_captureSelection.ToggleSelection(index);
	}

	public void SelectCapture(int index)
	{
		_captureSelection.Select(index);
	}

	public void ClampCaptureSelection(int count, float maxScroll)
	{
		_captureSelection.ClampSelection(count, maxScroll);
	}

	public void SetShelfRowCount(int rowCount)
	{
		if (ShelfRowCount != rowCount)
		{
			ShelfRowCount = rowCount;
			if (Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Shelf)
			{
				ApplyMode(IslandMode.Expanded);
			}
		}
	}

	internal void SetStatsDetailsOpen(bool open)
	{
		if (StatsDetailsOpen == open || Mode != IslandMode.Expanded || CurrentPanel != CardPanel.Widgets)
			return;
		StatsDetailsOpen = open;
		ApplyMode(IslandMode.Expanded);
	}

	public void UpdateWidgetColumnCount(int columnCount)
	{
		if (_widgetColumnCount != columnCount)
		{
			_widgetColumnCount = columnCount;
			if (Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Widgets)
			{
				ApplyMode(IslandMode.Expanded);
			}
		}
	}

	public void SetOverlayActive(bool active)
	{
		if (OverlayActive != active)
		{
			OverlayActive = active;
			RecomputeMode();
		}
	}

	public void SetOverlayWidth(float width)
	{
		if (!(Math.Abs(_overlayStripWidth - width) < 0.5f))
		{
			_overlayStripWidth = width;
			if (Mode == IslandMode.Overlay)
			{
				ApplyMode(IslandMode.Overlay);
			}
		}
	}

	internal void SetInputSwitchWidth(float width)
	{
		if (InputSwitchWidth == width) return;
		InputSwitchWidth = width;
		if (Mode != IslandMode.Hud || _hudKind != HudKind.InputSwitch) return;
		if (ReduceMotion) _panelBoundsSpring.SnapX(width);
		else _panelBoundsSpring.SetTarget(_panelBoundsSpring.Target with { X = width });
	}

	public void UpdateHud(bool visible, HudKind kind)
	{
		if (_hudVisible != visible || (visible && _hudKind != kind))
		{
			_hudVisible = visible;
			_hudKind = kind;
			if ((Mode == IslandMode.Hud) & visible)
			{
				ApplyMode(IslandMode.Hud);
			}
			else
			{
				RecomputeMode();
			}
		}
	}

	private CardPanel RequestedPanel => _panelSwitchPending && IsPanelAvailable(_pendingPanel) ? _pendingPanel : CurrentPanel;

	public void SelectPanel(CardPanel panel)
	{
		if (!IsPanelAvailable(panel)) return;
		if (Mode != IslandMode.Expanded)
		{
			CurrentPanel = panel;
			_preservePanelSelectionOnExpansion = true;
			return;
		}
		_pendingPanel = panel;
		_panelSwitchPending = panel != CurrentPanel;
		_panelSwitchProgressSpring.SetTarget(_panelSwitchPending ? 0f : 1f);
	}

	public void CyclePanel(int direction)
	{
		CardPanel[] panels = TabOrder.Where(IsPanelAvailable).ToArray();
		if (panels.Length >= 2)
		{
			int currentIndex = Array.IndexOf(panels, RequestedPanel);
			SelectPanel(panels[((currentIndex + direction) % panels.Length + panels.Length) % panels.Length]);
		}
	}

	public void Pulse()
	{
		if (!ReduceMotion && _attentionPulseSpring.Position < 1.02f)
		{
			_attentionPulseSpring.SetTarget(1.035f);
		}
	}

	private void RecomputeMode()
	{
		IslandMode targetMode = CardPanelModeRules.DetermineMode(CreateModeState());

		if (targetMode == IslandMode.Expanded && CurrentPanel == CardPanel.Media && !HasMediaSession)
		{
			SwitchPanel(CardPanel.Widgets);
		}
		if (targetMode != Mode)
		{
			ApplyMode(targetMode);
		}
		else if (targetMode == IslandMode.Compact)
		{
			ApplyCompactBoundsTarget();
		}
	}

	private void ApplyMode(IslandMode mode)
	{
		IslandMode previousMode = Mode;
		bool wasExpanded = Mode == IslandMode.Expanded;
		bool isExpanded = mode == IslandMode.Expanded;
		bool enteringExpanded = isExpanded && !wasExpanded;
		bool leavingExpanded = !isExpanded && wasExpanded;
		bool enteringHud = mode == IslandMode.Hud && previousMode != IslandMode.Hud;
		bool leavingHud = previousMode == IslandMode.Hud && mode != IslandMode.Hud;
		if (enteringExpanded)
		{
			_holdHiddenCollapse = false;
			_unfoldExpandedReveal = !IsCompactClosedMode(previousMode) && !ReduceMotion;
			_suppressCompactLayer = !IsCompactClosedMode(previousMode);
		}
		else if (leavingExpanded)
		{
			_unfoldExpandedReveal = false;
			_suppressCompactLayer = !IsCompactClosedMode(mode);
			_holdHiddenCollapse = mode == IslandMode.Hidden && Expansion > 0.5f;
		}
		else if (IsCompactClosedMode(mode))
		{
			_suppressCompactLayer = false;
			_holdHiddenCollapse = false;
			_unfoldExpandedReveal = false;
		}
		else if (_holdHiddenCollapse && mode != IslandMode.Hidden)
		{
			_holdHiddenCollapse = false;
		}
		else if (_unfoldExpandedReveal && mode != IslandMode.Expanded)
		{
			_unfoldExpandedReveal = false;
		}
		if (enteringHud)
		{
			// HUDs crossfade over the compact layer only when that is the state they return to.
			_suppressCompactLayer = !IsCompactClosedMode(previousMode);
		}
		else if (leavingHud && !IsCompactClosedMode(mode))
		{
			_suppressCompactLayer = true;
		}
		if (leavingExpanded)
		{
			if (RequestedPanel != CardPanel.Activities) LastPanel = RequestedPanel;
			LastExpandedSize = _panelBoundsSpring.Target;
			if (_holdHiddenCollapse)
				_heldCollapseTarget = new SpringVector(LastExpandedSize.X, 0f);
			_panelSwitchPending = false;
			_panelSwitchProgressSpring.SetTarget(1f);
		}
		if (leavingExpanded && HasMediaSession)
		{
			_restoreMediaPanelAfterCollapse = true;
		}
		bool preserveExplicitPanelSelection = _preservePanelSelectionOnExpansion;
		if (enteringExpanded)
		{
			// Keep the last detail frame during collapse, but always reopen on the grid.
			StatsDetailsOpen = false;
			_restoreMediaPanelAfterCollapse = false;
			if (!preserveExplicitPanelSelection || !IsPanelAvailable(CurrentPanel))
			{
				CurrentPanel = ResolvePanelForExpansion();
			}
			_preservePanelSelectionOnExpansion = false;
		}
		if (enteringExpanded && PrimaryActivity == IslandActivity.Agent && AgentsEnabled && !preserveExplicitPanelSelection)
		{
			CurrentPanel = CardPanel.Agents;
		}
		Mode = mode;
		RefreshActivitySlots();
		SpringSpec springSpec = (isExpanded && !ReduceMotion) ? SpringSpec.Expanded : SpringSpec.Default;
		_panelBoundsSpring.SetSpec(springSpec);
		_compactArtAnchorSpring.SetSpec(springSpec);
		_compactArtSizeSpring.Spec = springSpec;
		_compactArtRadiusSpring.Spec = springSpec;
		switch (mode)
		{
			case IslandMode.Idle:
				_panelBoundsSpring.SetTarget(CardPanelSpringTargets.Idle(CompactMetrics, IdleWidth, _sidePlacement));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Compact:
				_panelBoundsSpring.SetTarget(GetCompactSpringVector());
				ResetCompactArtAnimators();
				break;
			case IslandMode.Slim:
				_panelBoundsSpring.SetTarget(CardPanelSpringTargets.Slim(_metrics, _sidePlacement));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Hud:
				_panelBoundsSpring.SetTarget(CardPanelSpringTargets.Hud(_metrics, _hudKind, _sidePlacement, InputSwitchWidth));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Overlay:
				_panelBoundsSpring.SetTarget(CardPanelSpringTargets.Overlay(_metrics, _overlayStripWidth));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Hidden:
				_panelBoundsSpring.SetTarget(_holdHiddenCollapse
					? _heldCollapseTarget
					: CardPanelSpringTargets.Hidden(_metrics, _sidePlacement));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Expanded:
				SpringVector expanded = ExpandedPanelSize(CurrentPanel);
				if (enteringExpanded && !IsCompactClosedMode(previousMode) && !ReduceMotion)
				{
					// Hidden, slim and overlay states are not the compact pill. Keep the full card
					// width and unfold its height from the top instead of morphing through a small pill.
					float startHeight = Math.Clamp(_panelBoundsSpring.Position.Y, 0f, expanded.Y);
					_panelBoundsSpring.SnapTo(new SpringVector(expanded.X, startHeight));
				}
				_panelBoundsSpring.SetTarget(expanded);
				_compactArtAnchorSpring.SetTarget(new SpringVector(_metrics.ExpandedArtInset, _metrics.ExpandedArtTop));
				_compactArtSizeSpring.SetTarget(_metrics.ExpandedArtSize);
				_compactArtRadiusSpring.SetTarget(_metrics.ExpandedArtRadius);
				break;
		}
		float gap = IsCompactClosedMode(mode) ? CompactTopGap : TopGap;
		if (mode == IslandMode.Idle && CompactOverride is { } compact && TopGap == _metrics.TopOffset)
			gap += (compact.CompactHeight - compact.IdleHeight) / 2f;
		_topOffsetSpring.SetTarget(CardPanelSpringTargets.TopOffset(mode, _isNotchShape, gap));
		_expandedProgressSpring.SetTarget(isExpanded ? 1f : 0f);
		_slimProgressSpring.SetTarget((mode == IslandMode.Slim) ? 1f : 0f);
		_hudProgressSpring.SetTarget((mode == IslandMode.Hud) ? 1f : 0f);
	}

	private SpringVector ExpandedPanelSize(CardPanel panel) => CardPanelSpringTargets.Expanded(_metrics, panel,
		ShelfRowCount, ActiveCaptureKind.HasValue, WidgetColumnCount, ShowTickerStrip, ActivitySlots.Activities.Count);

	public float GetPanelHeight(CardPanel panel)
	{
		return ExpandedPanelSize(panel).Y;
	}

	public bool UsesSideHud => IsSidePlacement
			&& _hudKind is HudKind.Volume or HudKind.Brightness;

	private SpringVector GetCompactSpringVector()
	{
		var size = CardPanelSpringTargets.Compact(CompactMetrics, _sidePlacement, HasMediaSession, PrimaryActivity,
			_titleInPill, CompactMediaTitleWidth, _compactAgentWidth);
		if (CompactOverride is { } housing) size.X = MathF.Max(size.X, housing.IdleWidth);
		return size;
	}

	private void ResetCompactArtAnimators()
	{
		// Keep the measured title and the artwork slot fixed as the cover shrinks.
		float inset = CompactArtworkInset + (_metrics.CompactArtSize - CompactMetrics.CompactArtSize) / 2f;
		_compactArtAnchorSpring.SetTarget(CardPanelSpringTargets.CompactArtAnchor(CompactMetrics, _sidePlacement, inset));
		_compactArtSizeSpring.SetTarget(CompactMetrics.CompactArtSize);
		_compactArtRadiusSpring.SetTarget(CompactMetrics.CompactArtRadius);
	}

	public float CompactArtworkInset => RevealGeometry.ClampStart(_metrics.CompactArtInset, RevealGeometry.ComputeReveal(_metrics.CompactHeight, 0f, _metrics.ExpandedRadius, false, CornerRoundness), _metrics.CompactArtRadius * Math.Clamp(CornerRoundness, 0f, 1f));

	internal void SnapCompanion()
	{
		_companionSeparation.SnapTo(CompanionTarget);
		_compactSpan.SnapTo(TargetSpan);
	}

	private void AdvanceCompanion(float seconds)
	{
		float target = CompanionTarget;
		if (target == 0f && _companionSeparation.IsSettled && CompanionSeparation == 0f) return;
		if (ReduceMotion)
		{
			SnapCompanion();
			return;
		}
		// Follow compact title/slot changes, never the expanding card's far corner.
		if (target > 0f)
		{
			if (CompanionSeparation == 0f || (_sidePlacement ? Height : Width) == TargetSpan)
				_compactSpan.SnapTo(TargetSpan);
			else
				_compactSpan.SetTarget(TargetSpan);
			// Wait until the returning card is within one radius of compact thickness.
			if ((_sidePlacement ? Width : Height) > 1.5f * CompanionDiameter)
				target = 0f;
		}
		_compactSpan.Step(seconds);
		_companionSeparation.SetTarget(target);
		// Only the outward landing bounces. No second nudge after absorption.
		if (_companionSeparation.Step(seconds) <= 0f && target == 0f)
		{
			_companionSeparation.SnapTo(0f);
			_compactSpan.SnapTo(TargetSpan);
		}
	}

	public void AdvanceAnimations(float deltaSeconds)
	{
		deltaSeconds *= AnimationSpeedMultiplier;
		_panelBoundsSpring.Step(deltaSeconds);
		AdvanceCompanion(deltaSeconds);
		_topOffsetSpring.Step(deltaSeconds);
		_expandedProgressSpring.Step(deltaSeconds);
		_slimProgressSpring.Step(deltaSeconds);
		_hudProgressSpring.Step(deltaSeconds);
		_compactArtAnchorSpring.Step(deltaSeconds);
		_compactArtSizeSpring.Step(deltaSeconds);
		_compactArtRadiusSpring.Step(deltaSeconds);
		_attentionPulseSpring.Step(deltaSeconds);
		_panelSwitchProgressSpring.Step(deltaSeconds);
		_captureSelection.Step(deltaSeconds);
		_presenceSpring.Step(deltaSeconds);
		if (_unfoldExpandedReveal && Mode == IslandMode.Expanded && _panelBoundsSpring.IsSettled && _expandedProgressSpring.IsSettled)
		{
			_unfoldExpandedReveal = false;
		}
		if (_holdHiddenCollapse && Mode == IslandMode.Hidden && _panelBoundsSpring.Position.Y <= 0.75f)
		{
			_holdHiddenCollapse = false;
			_expandedProgressSpring.SnapTo(0f);
			_panelBoundsSpring.SnapTo(CardPanelSpringTargets.Hidden(_metrics, _sidePlacement));
		}
		if (_attentionPulseSpring.IsSettled && _attentionPulseSpring.Target > 1f)
		{
			_attentionPulseSpring.SetTarget(1f);
		}
		if (_restoreMediaPanelAfterCollapse && Mode != IslandMode.Expanded && Expansion < RevealVisibilityThreshold)
		{
			_restoreMediaPanelAfterCollapse = false;
			if (HasMediaSession && !_panelSwitchPending)
			{
				CurrentPanel = CardPanel.Media;
			}
		}
		if (_panelSwitchPending && _panelSwitchProgressSpring.Position < 0.08f)
		{
			CommitPanelSwitch();
		}
	}

	private void CommitPanelSwitch()
	{
		SwitchPanel(RequestedPanel);
		_panelSwitchPending = false;
		_panelSwitchProgressSpring.SetTarget(1f);
	}

	public void SnapToTargets()
	{
		if (_panelSwitchPending)
			CommitPanelSwitch();
		_unfoldExpandedReveal = false;
		if (_holdHiddenCollapse)
		{
			_holdHiddenCollapse = false;
			_panelBoundsSpring.SnapTo(CardPanelSpringTargets.Hidden(_metrics, _sidePlacement));
		}
		_panelBoundsSpring.SnapTo(_panelBoundsSpring.Target);
		SnapCompanion();
		_topOffsetSpring.SnapTo(_topOffsetSpring.Target);
		_expandedProgressSpring.SnapTo(_expandedProgressSpring.Target);
		_slimProgressSpring.SnapTo(_slimProgressSpring.Target);
		_hudProgressSpring.SnapTo(_hudProgressSpring.Target);
		_compactArtAnchorSpring.SnapTo(_compactArtAnchorSpring.Target);
		_compactArtSizeSpring.SnapTo(_compactArtSizeSpring.Target);
		_compactArtRadiusSpring.SnapTo(_compactArtRadiusSpring.Target);
		_attentionPulseSpring.SnapTo(1f);
		_panelSwitchProgressSpring.SnapTo(1f);
		_captureSelection.SnapToTargets();
		_presenceSpring.SnapTo(_presenceSpring.Target);
	}
}
