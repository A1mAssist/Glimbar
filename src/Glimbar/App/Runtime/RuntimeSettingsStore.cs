using System;
using System.Collections.Concurrent;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Windowing;

namespace Glimbar.App.Runtime;

internal sealed class RuntimeSettingsStore : IDisposable
{
	private readonly ConcurrentQueue<Func<AppSettings, AppSettings>> _edits = new();
	private readonly SettingsSaveQueue _saves;
	private AppSettings _current;
	private AppSettings? _savedImport;
	private bool _disposed;

	internal RuntimeSettingsStore(AppSettings initial, Action onSaveFailed, Func<AppSettings, bool>? save = null)
	{
		_current = initial;
		_saves = new SettingsSaveQueue(save ?? AppSettings.TrySave, onSaveFailed);
	}

	internal AppSettings Current => _current;

	internal ConcurrentQueue<Func<AppSettings, AppSettings>> PendingEdits => _edits;

	internal void QueueEdit(Func<AppSettings, AppSettings> edit) => _edits.Enqueue(edit);

	internal AppSettings? TryCommitImport(AppSettings current, SettingsStore.StagedImport stage)
	{
		// Run in edit order. Never overwrite edits made after the user reviewed this snapshot.
		// A temporary scene is not persisted and can change while the review is open.
		var original = stage.Preview.Original;
		if (original.ActiveScene != current.ActiveScene) original = original with { ActiveScene = current.ActiveScene };
		if (current != original || !_saves.TryCommitImport(stage))
		{
			if (ReferenceEquals(current, _current)) _savedImport = current;
			return null;
		}
		_savedImport = stage.Preview.Updated with { ActiveScene = current.ActiveScene };
		return _savedImport;
	}

	internal bool ApplyPending(out AppSettings previous, out AppSettings updated)
	{
		previous = _current;
		if (DrainEdits(previous, _edits) is not { } next)
		{
			updated = previous;
			return false;
		}
		_current = next;
		updated = next;
		// A second save of the import itself would rotate away the pre-import backup.
		if (!ReferenceEquals(next, _savedImport)) _saves.Enqueue(next);
		_savedImport = null;
		return true;
	}

	internal void Save() => _saves.Enqueue(_current);

	internal void RetrySave() => _saves.Retry();

	internal void Set(AppSettings settings) => _current = settings;

	internal void Replace(AppSettings settings)
	{
		_current = settings;
		_saves.Enqueue(settings);
	}

	internal static AppSettings? DrainEdits(AppSettings current, ConcurrentQueue<Func<AppSettings, AppSettings>> edits)
	{
		AppSettings? updated = null;
		while (edits.TryDequeue(out Func<AppSettings, AppSettings>? edit))
		{
			try
			{
				updated = edit(updated ?? current);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings edit skipped: " + exception.Message);
			}
		}
		return updated;
	}

	internal static AppSettings LoadStartupSettings()
	{
		AppSettings settings = WallpaperSafetyGuard.ApplySafetyRecovery(SurfaceSafetyGuard.ApplyRolloutRecovery(AppSettings.Load()));
		string? affectedAdapter = D3D12CompositionRenderer.FindAffectedAdapterName();
		D3D12CompositionRenderer.AffectedAdapterName = affectedAdapter;
		D3D12CompositionRenderer.SetSoftwareRenderingForced(GraphicsAdapterPolicy.ShouldUseSoftware(settings.ProcessorDrawing, settings.CardDrawing, affectedAdapter != null));
		if (settings.ProcessorDrawing)
		{
			AppLogger.Log("Graphics: drawing with the processor (Settings > Advanced)");
		}
		else if (D3D12CompositionRenderer.IsSoftwareRenderingForced())
		{
			AppLogger.Log("Graphics: drawing with the processor by default: " + affectedAdapter + " drives a screen (RTX 50 drivers can show a black box round the island; Settings > Advanced turns this off)");
		}
		else if (affectedAdapter != null)
		{
			AppLogger.Log("Graphics: " + affectedAdapter + " drives a screen; the graphics card draws (processor drawing turned off in Settings > Advanced)");
		}
		if (Enum.TryParse<IslandPosition>(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_POSITION"), true, out IslandPosition position))
			settings = settings with { Position = position, EdgeMargin = 220 };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_SURFACE") is { Length: > 0 } surface)
			settings = settings with { Surface = surface, Accent = ThemePalette.GetMatchingAccentKey(surface) ?? settings.Accent };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_STRIP_EVERYWHERE") == "1")
			settings = settings with { GamerOverlay = true, GameStripEverywhere = true };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_BAR") is { Length: > 0 } bar)
			settings = settings with { ProgressBar = bar };
		GlimbarLocalization.SetLanguage(settings.Language);
		return settings;
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_saves.Dispose();
	}
}
