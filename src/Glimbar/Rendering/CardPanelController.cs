using System;
using System.Linq;
using Glimbar.Core.Activities;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Rendering;

internal readonly record struct CardPanelModeState(
	bool ForceSlim,
	bool OpenRequested,
	bool HudVisible,
	HudKind HudKind,
	bool Covered,
	bool HiddenUntilHover,
	MaximizedIslandMode MaximizedWindowMode,
	bool HasMediaSession,
	bool AnimateIdleFace,
	IslandActivity PrimaryActivity,
	IslandActivity CompanionActivity,
	bool OverlayActive,
	bool AllowExpansionWithoutMedia,
	bool ShowMediaWhenHidden = false,
	bool MediaPlaying = false);

internal static class CardPanelModeRules
{
	public static IslandMode DetermineMode(CardPanelModeState state)
	{
		if (state.ForceSlim && !state.OpenRequested)
		{
			return IslandMode.Slim;
		}

		if (state.HudVisible && IsExpansionBlockingHud(state.HudKind))
		{
			return IslandMode.Hud;
		}

		if (state.OpenRequested && state.AllowExpansionWithoutMedia)
		{
			return IslandMode.Expanded;
		}

		if (state.OverlayActive)
		{
			return state.HudVisible ? IslandMode.Hud : IslandMode.Overlay;
		}

		if (state.OpenRequested)
		{
			return IslandMode.Idle;
		}

		if (state.HudVisible)
		{
			return IslandMode.Hud;
		}

		bool mediaPlaying = state.ShowMediaWhenHidden && state.HasMediaSession && state.MediaPlaying
			&& (state.PrimaryActivity == IslandActivity.Media || state.CompanionActivity == IslandActivity.Media);
		bool liveActivity = IsLiveActivity(state.PrimaryActivity) || IsLiveActivity(state.CompanionActivity);
		if (state.HiddenUntilHover && !liveActivity && !mediaPlaying)
		{
			return IslandMode.Hidden;
		}

		if (state.Covered && state.MaximizedWindowMode == MaximizedIslandMode.Slim)
		{
			return IslandMode.Slim;
		}
		if (state.Covered && state.MaximizedWindowMode == MaximizedIslandMode.Hidden)
		{
			return IslandMode.Hidden;
		}

		return state.PrimaryActivity != IslandActivity.None && !IsIdleFaceVisible(state) || mediaPlaying
			? IslandMode.Compact
			: IslandMode.Idle;
	}

	private static bool IsLiveActivity(IslandActivity activity)
	{
		return activity is IslandActivity.Call or IslandActivity.Recording or IslandActivity.Download
			or IslandActivity.Export or IslandActivity.Agent;
	}

	public static bool IsExpansionBlockingHud(HudKind hudKind)
	{
		return hudKind is HudKind.Notification
			or HudKind.Welcome
			or HudKind.TimerDone
			or HudKind.Copied
			or HudKind.Reminder;
	}

	public static bool IsNotificationSizedHud(HudKind hudKind)
	{
		return hudKind is HudKind.Notification or HudKind.Welcome;
	}

	public static bool IsIdleFaceVisible(CardPanelModeState state)
	{
		return state.AnimateIdleFace
			&& state.HasMediaSession
			&& state.PrimaryActivity == IslandActivity.Media
			&& state.CompanionActivity == IslandActivity.None;
	}
}

public sealed class CardPanelController
{
	public static readonly CardPanel[] TabOrder = new CardPanel[11]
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
		CardPanel.Call
	};

	private readonly IslandMetrics _metrics;

	private float _overlayStripWidth;

	private readonly TwoAxisSpring _panelBoundsSpring;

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

	private bool _forceSlim;

	private CardPanel _pendingPanel;

	private bool _panelSwitchPending;

	private bool _restoreMediaPanelAfterCollapse;

	public IslandMode Mode { get; private set; }

	public bool HasMediaSession { get; private set; }

	public bool IsMediaPlaying => _mediaPlaying;

	public bool AnimateIdleFace { get; private set; }

	public bool FocusTimerActive { get; private set; }

	public bool OverlayActive { get; private set; }

	private readonly ActivitySlotCoordinator _activitySlots = new();
	private bool _liveCall;
	private bool _liveRecording;
	private bool _liveAgent;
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
			if (value && !_presenceSpring.IsSettled)
				_presenceSpring.SnapTo(_presenceSpring.Target);
		}
	}

	public bool ShowTickerStrip { get; private set; }

	private readonly SpringState _captureSelectionSpring = new SpringState(SpringSpec.FromResponse(0.42f, 0.86f));

	private readonly SpringState _captureScrollSpring = new SpringState(SpringSpec.FromResponse(0.38f, 1f));

	public CaptureKind? ActiveCaptureKind { get; private set; }

	public bool CaptureGridView { get; private set; }

	public int SelectedCaptureIndex { get; private set; } = -1;

	public int ShelfRowCount { get; private set; }

	public int WidgetColumnCount { get; private set; } = 2;

	public float AnimationSpeedMultiplier { get; set; } = 1f;

	public CardPanelController(IslandMetrics metrics)
	{
		_metrics = metrics;
		_overlayStripWidth = metrics.OverlayWidth;
		_panelBoundsSpring = new TwoAxisSpring(SpringSpec.Default, new SpringVector(_metrics.IdleWidth, _metrics.IdleHeight));
		_topOffsetSpring = new SpringState(SpringSpec.Default, _metrics.TopOffset);
		_expandedProgressSpring = new SpringState(SpringSpec.Fade);
		_slimProgressSpring = new SpringState(SpringSpec.Fade);
		_hudProgressSpring = new SpringState(SpringSpec.Fade);
		_compactArtAnchorSpring = new TwoAxisSpring(SpringSpec.Default, GetCompactArtAnchorSpringVector());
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
			MediaPlaying: _mediaPlaying);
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

	public float IdleWidth => _idleWidthOverride ?? _metrics.IdleWidth;

	public void SetIdleWidth(float width)
	{
		if (_idleWidthOverride != width)
		{
			_idleWidthOverride = width;
			if (Mode == IslandMode.Idle)
			{
				_panelBoundsSpring.SetTarget(GetIdleSpringVector());
			}
		}
	}

	private SpringVector GetIdleSpringVector()
	{
		return OrientSpringVectorForSidePlacement(IdleWidth, _metrics.IdleHeight, _metrics.SideIdleWidth, _metrics.SideIdleHeight);
	}

	private SpringVector GetExpandedPanelSpringVector(CardPanel panel)
	{
		return new SpringVector(_metrics.ExpandedWidth, GetPanelHeight(panel));
	}

	public bool TitleInPill => _titleInPill;

	public void SetTitleInPill(bool enabled)
	{
		if (_titleInPill != enabled)
		{
			_titleInPill = enabled;
			RecomputeMode();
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
			CurrentPanel = panel;
			if (Mode == IslandMode.Expanded)
			{
				_panelBoundsSpring.SetTarget(GetExpandedPanelSpringVector(panel));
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

	public float CornerRadius => RevealGeometry.ComputeReveal(MathF.Min(Width, Height), Expansion, _metrics.ExpandedRadius, false, CornerRoundness);

	public float Expansion => Math.Clamp(_expandedProgressSpring.Position, 0f, 1f);

	public float SlimProgress => Math.Clamp(_slimProgressSpring.Position, 0f, 1f);

	public float HudProgress => Math.Clamp(_hudProgressSpring.Position, 0f, 1f);

	public bool UsesLargeHud => CardPanelModeRules.IsNotificationSizedHud(_hudKind)
			|| _hudKind == HudKind.Reminder;

	public float CompactOpacity => (1f - Math.Clamp(Expansion / 0.3f, 0f, 1f)) * (1f - SlimProgress) * (1f - HudProgress);

	public float ExpandedOpacity => Math.Clamp((Expansion - 0.3f) / 0.5f, 0f, 1f) * Math.Clamp(_panelSwitchProgressSpring.Position, 0f, 1f);

	public SpringVector ArtworkAnchor => _compactArtAnchorSpring.Position;

	public float ArtworkSize => _compactArtSizeSpring.Position;

	public float ArtworkRadius => _compactArtRadiusSpring.Position;

	public float PulseScale => _attentionPulseSpring.Position;

	public bool IsAnimating => !_panelBoundsSpring.IsSettled || !_topOffsetSpring.IsSettled ||
		!_expandedProgressSpring.IsSettled || !_slimProgressSpring.IsSettled || !_hudProgressSpring.IsSettled ||
		!_compactArtAnchorSpring.IsSettled || !_compactArtSizeSpring.IsSettled || !_compactArtRadiusSpring.IsSettled ||
		!_attentionPulseSpring.IsSettled || !_panelSwitchProgressSpring.IsSettled ||
		!_captureSelectionSpring.IsSettled || !_captureScrollSpring.IsSettled || !_presenceSpring.IsSettled;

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

	public bool CanExpand => HasMediaSession || AllowExpansionWithoutMedia;

	public bool SetMediaSessionAvailable(bool available)
	{
		if (HasMediaSession == available)
		{
			return false;
		}
		HasMediaSession = available;
		_activitySlots.SetActive(IslandActivity.Media, available);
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
		_activitySlots.SetActive(IslandActivity.FocusTimer, active);
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	public bool SetLiveActivities(bool call, bool recording, bool agent, bool export, bool download)
	{
		if (_liveCall == call && _liveRecording == recording && _liveAgent == agent &&
			_liveExport == export && _liveDownload == download)
			return false;
		_liveCall = call;
		_liveRecording = recording;
		_liveAgent = agent;
		_liveExport = export;
		_liveDownload = download;
		_activitySlots.SetActive(IslandActivity.Download, download);
		_activitySlots.SetActive(IslandActivity.Export, export);
		_activitySlots.SetActive(IslandActivity.Agent, agent);
		_activitySlots.SetActive(IslandActivity.Recording, recording);
		_activitySlots.SetActive(IslandActivity.Call, call);
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	public bool SwapCompanion()
	{
		if (_isNotchShape || !_activitySlots.SwapCompanion())
			return false;
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	public bool DismissActivity(IslandActivity activity)
	{
		if (!_activitySlots.Dismiss(activity))
			return false;
		RefreshActivitySlots();
		RecomputeMode();
		return true;
	}

	private void RefreshActivitySlots()
	{
		bool frozen = _openRequested || Mode == IslandMode.Expanded;
		_activitySlots.Refresh(frozen);
		IslandActivity primary = _activitySlots.Primary;
		IslandActivity companion = _isNotchShape ? IslandActivity.None : _activitySlots.Companion;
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

	public float CapturePosition => _captureSelectionSpring.Position;

	public int CaptureTargetIndex => (int)MathF.Round(_captureSelectionSpring.Target);

	public float CaptureScrollOffset => _captureScrollSpring.Position;

	public float CaptureScrollTarget => _captureScrollSpring.Target;

	public void OpenCaptures(CaptureKind kind)
	{
		bool wasClosed = !ActiveCaptureKind.HasValue;
		ActiveCaptureKind = (CaptureKind?)kind;
		SelectedCaptureIndex = -1;
		_captureSelectionSpring.SnapTo(0f);
		_captureScrollSpring.SnapTo(0f);
		if (wasClosed && Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Launcher)
		{
			ApplyMode(IslandMode.Expanded);
		}
	}

	public void CloseCaptures()
	{
		if (ActiveCaptureKind.HasValue)
		{
			ActiveCaptureKind = null;
			SelectedCaptureIndex = -1;
			if (Mode == IslandMode.Expanded && CurrentPanel == CardPanel.Launcher)
			{
				ApplyMode(IslandMode.Expanded);
			}
		}
	}

	public void ToggleCaptureGrid()
	{
		CaptureGridView = !CaptureGridView;
		SelectedCaptureIndex = -1;
		_captureScrollSpring.SnapTo(0f);
	}

	public void SetCaptureTarget(int index, int count)
	{
		if (count > 0)
		{
			int selectedIndex = Math.Clamp(index, 0, count - 1);
			if (selectedIndex != CaptureTargetIndex)
			{
				SelectedCaptureIndex = -1;
			}
			_captureSelectionSpring.SetTarget(selectedIndex);
		}
	}

	public void SetCaptureScrollTarget(float offset, float maxOffset)
	{
		SelectedCaptureIndex = -1;
		_captureScrollSpring.SetTarget(Math.Clamp(offset, 0f, MathF.Max(0f, maxOffset)));
	}

	public void ToggleCaptureSelection(int index)
	{
		SelectedCaptureIndex = (SelectedCaptureIndex == index) ? (-1) : index;
	}

	public void SelectCapture(int index)
	{
		SelectedCaptureIndex = index;
	}

	public void ClampCaptureSelection(int count, float maxScroll)
	{
		SelectedCaptureIndex = -1;
		if (count > 0 && _captureSelectionSpring.Target > (float)(count - 1))
		{
			_captureSelectionSpring.SetTarget(count - 1);
		}
		if (count == 0)
		{
			_captureSelectionSpring.SnapTo(0f);
		}
		if (_captureScrollSpring.Target > MathF.Max(0f, maxScroll))
		{
			_captureScrollSpring.SetTarget(MathF.Max(0f, maxScroll));
		}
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

	public void UpdateWidgetColumnCount(int columnCount)
	{
		if (WidgetColumnCount != columnCount)
		{
			WidgetColumnCount = columnCount;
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
		else if (targetMode == IslandMode.Compact && _panelBoundsSpring.Target != GetCompactSpringVector())
		{
			_panelBoundsSpring.SetTarget(GetCompactSpringVector());
		}
	}

	private void ApplyMode(IslandMode mode)
	{
		bool wasExpanded = Mode == IslandMode.Expanded;
		bool isExpanded = mode == IslandMode.Expanded;
		bool enteringExpanded = isExpanded && !wasExpanded;
		bool leavingExpanded = !isExpanded && wasExpanded;
		if (leavingExpanded)
		{
			LastPanel = RequestedPanel;
			LastExpandedSize = _panelBoundsSpring.Target;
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
			_restoreMediaPanelAfterCollapse = false;
			if (!preserveExplicitPanelSelection || !IsPanelAvailable(CurrentPanel))
			{
				CurrentPanel = ResolvePanelForExpansion();
			}
			_preservePanelSelectionOnExpansion = false;
		}
		if (enteringExpanded && PrimaryActivity == IslandActivity.Agent && !HasMediaSession && AgentsEnabled && !preserveExplicitPanelSelection)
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
				_panelBoundsSpring.SetTarget(GetIdleSpringVector());
				ResetCompactArtAnimators();
				break;
			case IslandMode.Compact:
				_panelBoundsSpring.SetTarget(GetCompactSpringVector());
				ResetCompactArtAnimators();
				break;
			case IslandMode.Slim:
				_panelBoundsSpring.SetTarget(OrientSpringVectorForSidePlacement(_metrics.SlimWidth, _metrics.SlimHeight, _metrics.SlimHeight, _metrics.SlimWidth));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Hud:
				{
					SpringVector hudSpringVector;
					if (_hudKind == HudKind.Reminder)
					{
						hudSpringVector = new SpringVector(_metrics.ReminderCardWidth, _metrics.NotificationHeight);
					}
					else if (CardPanelModeRules.IsNotificationSizedHud(_hudKind))
					{
						hudSpringVector = new SpringVector(_metrics.NotificationWidth, _metrics.NotificationHeight);
					}
					else
					{
						hudSpringVector = UsesSideHud
							? new SpringVector(_metrics.SideCompactWidth, _metrics.SideHudHeight)
							: new SpringVector(_metrics.HudWidth, _metrics.HudHeight);
					}
					_panelBoundsSpring.SetTarget(hudSpringVector);
					ResetCompactArtAnimators();
					break;
				}
			case IslandMode.Overlay:
				_panelBoundsSpring.SetTarget(new SpringVector(_overlayStripWidth, _metrics.OverlayHeight));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Hidden:
				_panelBoundsSpring.SetTarget(OrientSpringVectorForSidePlacement(_metrics.SlimWidth, 0f, 0f, _metrics.SlimWidth));
				ResetCompactArtAnimators();
				break;
			case IslandMode.Expanded:
				_panelBoundsSpring.SetTarget(GetExpandedPanelSpringVector(CurrentPanel));
				_compactArtAnchorSpring.SetTarget(new SpringVector(_metrics.ExpandedArtInset, _metrics.ExpandedArtTop));
				_compactArtSizeSpring.SetTarget(_metrics.ExpandedArtSize);
				_compactArtRadiusSpring.SetTarget(_metrics.ExpandedArtRadius);
				break;
		}
		bool hideTopOffset = mode is IslandMode.Slim or IslandMode.Hidden;
		_topOffsetSpring.SetTarget((hideTopOffset || IsNotchShape) ? 0f : TopGap);
		_expandedProgressSpring.SetTarget(isExpanded ? 1f : 0f);
		_slimProgressSpring.SetTarget((mode == IslandMode.Slim) ? 1f : 0f);
		_hudProgressSpring.SetTarget((mode == IslandMode.Hud) ? 1f : 0f);
	}

	public float GetPanelHeight(CardPanel panel)
	{
		return panel switch
		{
			CardPanel.Shelf => _metrics.ShelfHeight + (float)Math.Clamp(ShelfRowCount - _metrics.ShelfBaseRows, 0, _metrics.ShelfMaxRows - _metrics.ShelfBaseRows) * _metrics.ShelfRowStep,
			CardPanel.Phone => _metrics.PhoneShareHeight,
			CardPanel.Controls => _metrics.ControlsHeight,
			CardPanel.Launcher => (!ActiveCaptureKind.HasValue) ? _metrics.LauncherHeight : _metrics.CapturesHeight,
			CardPanel.Clipboard => _metrics.ClipboardHeight,
			CardPanel.Notifications => _metrics.NotificationsHeight,
			CardPanel.Tiles => _metrics.TilesHeight,
			CardPanel.Widgets => ((WidgetColumnCount == 1) ? _metrics.WidgetsOneRowHeight : _metrics.WidgetsHeight) + (ShowTickerStrip ? _metrics.TickerStripHeight : 0f),
			CardPanel.Call => _metrics.CallHeight,
			CardPanel.Agents => _metrics.AgentsHeight,
			CardPanel.Proxy => _metrics.ProxyHeight,
			CardPanel.Media => _metrics.MusicHeight,
			_ => _metrics.ExpandedHeight,
		};
	}

	private SpringVector OrientSpringVectorForSidePlacement(float horizontalWidth, float horizontalHeight, float sideWidth, float sideHeight)
	{
		if (!IsSidePlacement)
		{
			return new SpringVector(horizontalWidth, horizontalHeight);
		}
		return new SpringVector(sideWidth, sideHeight);
	}

	public bool UsesSideHud => IsSidePlacement
			&& _hudKind is HudKind.Volume or HudKind.Brightness;

	private SpringVector GetCompactSpringVector()
	{
		return IsSidePlacement
			? new SpringVector(_metrics.SideCompactWidth, PrimaryActivity == IslandActivity.Media ? _metrics.SideCompactHeight : _metrics.SideActivityHeight)
			: new SpringVector(GetCompactPillWidth(), _metrics.CompactHeight);
	}

	private float GetCompactPillWidth()
	{
		if (PrimaryActivity == IslandActivity.Media && HasMediaSession)
		{
			return TitleInPill ? _metrics.CompactTitleWidth : _metrics.CompactWidth;
		}
		switch (PrimaryActivity)
		{
			case IslandActivity.FocusTimer:
				return _metrics.TimerPillWidth;
			case IslandActivity.Download:
			case IslandActivity.Export:
				return _metrics.DownloadPillWidth;
			case IslandActivity.Call:
				return _metrics.ActivityPillWidth;
			case IslandActivity.Recording:
				return _metrics.RecordingPillWidth;
			case IslandActivity.Agent:
				return _metrics.AgentPillWidth;
		}
		return _metrics.TimerPillWidth;
	}

	private void ResetCompactArtAnimators()
	{
		_compactArtAnchorSpring.SetTarget(GetCompactArtAnchorSpringVector());
		_compactArtSizeSpring.SetTarget(_metrics.CompactArtSize);
		_compactArtRadiusSpring.SetTarget(_metrics.CompactArtRadius);
	}

	private SpringVector GetCompactArtAnchorSpringVector()
	{
		if (!IsSidePlacement)
		{
			return new SpringVector(CompactArtworkInset, (_metrics.CompactHeight - _metrics.CompactArtSize) / 2f);
		}
		return new SpringVector((_metrics.SideCompactWidth - _metrics.CompactArtSize) / 2f, (_metrics.SideCompactWidth - _metrics.CompactArtSize) / 2f);
	}

	public float CompactArtworkInset => RevealGeometry.ClampStart(_metrics.CompactArtInset, RevealGeometry.ComputeReveal(_metrics.CompactHeight, 0f, _metrics.ExpandedRadius, false, CornerRoundness), _metrics.CompactArtRadius * Math.Clamp(CornerRoundness, 0f, 1f));

	public void AdvanceAnimations(float deltaSeconds)
	{
		deltaSeconds *= AnimationSpeedMultiplier;
		_panelBoundsSpring.Step(deltaSeconds);
		_topOffsetSpring.Step(deltaSeconds);
		_expandedProgressSpring.Step(deltaSeconds);
		_slimProgressSpring.Step(deltaSeconds);
		_hudProgressSpring.Step(deltaSeconds);
		_compactArtAnchorSpring.Step(deltaSeconds);
		_compactArtSizeSpring.Step(deltaSeconds);
		_compactArtRadiusSpring.Step(deltaSeconds);
		_attentionPulseSpring.Step(deltaSeconds);
		_panelSwitchProgressSpring.Step(deltaSeconds);
		_captureSelectionSpring.Step(deltaSeconds);
		_captureScrollSpring.Step(deltaSeconds);
		_presenceSpring.Step(deltaSeconds);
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
		_panelBoundsSpring.SnapTo(_panelBoundsSpring.Target);
		_topOffsetSpring.SnapTo(_topOffsetSpring.Target);
		_expandedProgressSpring.SnapTo(_expandedProgressSpring.Target);
		_slimProgressSpring.SnapTo(_slimProgressSpring.Target);
		_hudProgressSpring.SnapTo(_hudProgressSpring.Target);
		_compactArtAnchorSpring.SnapTo(_compactArtAnchorSpring.Target);
		_compactArtSizeSpring.SnapTo(_compactArtSizeSpring.Target);
		_compactArtRadiusSpring.SnapTo(_compactArtRadiusSpring.Target);
		_attentionPulseSpring.SnapTo(1f);
		_panelSwitchProgressSpring.SnapTo(1f);
		_captureSelectionSpring.SnapTo(_captureSelectionSpring.Target);
		_captureScrollSpring.SnapTo(_captureScrollSpring.Target);
		_presenceSpring.SnapTo(_presenceSpring.Target);
	}
}
