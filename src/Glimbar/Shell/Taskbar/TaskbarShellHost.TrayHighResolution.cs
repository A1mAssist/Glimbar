using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private readonly ConcurrentDictionary<string, TrayArtworkCandidate> _trayHighResolutionCandidates = new(StringComparer.OrdinalIgnoreCase);
	private readonly ConcurrentDictionary<string, byte> _trayHighResolutionPending = new(StringComparer.OrdinalIgnoreCase);
	// Decisions belong to one immutable live SKImage. A new tray state is checked again.
	private readonly ConditionalWeakTable<SKImage, TrayArtworkDecision> _trayArtworkDecisions = new();
	private readonly Dictionary<int, string> _trayExecutablePaths = new();

	private SKImage ResolveTrayArtwork(SKImage live, int processId)
	{
		int targetSize = GetLargeIconSize();
		if (live.Width != live.Height || processId <= 0 || targetSize <= live.Width)
		{
			return live;
		}
		if (!_trayExecutablePaths.TryGetValue(processId, out string? executablePath))
		{
			executablePath = HiddenTrayIconResolver.GetCanonicalProcessExecutablePath(processId);
			_trayExecutablePaths[processId] = executablePath;
		}
		if (executablePath.Length == 0)
		{
			return live;
		}
		string key = targetSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + executablePath;
		if (!_trayHighResolutionCandidates.TryGetValue(key, out TrayArtworkCandidate? candidate))
		{
			if (_trayHighResolutionPending.TryAdd(key, 0))
			{
				StartTrayArtworkWorker(key, executablePath, targetSize);
			}
			return live;
		}
		if (candidate.Image is not { } artwork)
		{
			return live;
		}
		if (_trayArtworkDecisions.TryGetValue(live, out TrayArtworkDecision? decision) && ReferenceEquals(decision.Candidate, candidate))
		{
			return decision.Artwork;
		}
		bool matches = TrayHighResolutionMatcher.Matches(artwork, live);
		if (matches && TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: {System.IO.Path.GetFileName(executablePath)} uses its {artwork.Width}px icon instead of the {live.Width}px tray picture");
		}
		decision = new TrayArtworkDecision(candidate, matches ? artwork : live);
		_trayArtworkDecisions.Remove(live);
		_trayArtworkDecisions.Add(live, decision);
		return decision.Artwork;
	}

	private void StartTrayArtworkWorker(string key, string executablePath, int targetSize)
	{
		Thread worker = new(() => LoadTrayArtwork(key, executablePath, targetSize))
		{
			IsBackground = true,
			Name = "Glimbar tray artwork",
			Priority = ThreadPriority.BelowNormal
		};
		worker.SetApartmentState(ApartmentState.STA);
		worker.Start();
	}

	private void LoadTrayArtwork(string key, string executablePath, int targetSize)
	{
		SKImage? artwork = null;
		try
		{
			if (executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
			{
				artwork = TaskbarIconCache.LoadIcon(executablePath, targetSize) ?? ShellIconExtractor.GetShellIcon(executablePath, targetSize);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Taskbar: the high-resolution icon of {System.IO.Path.GetFileName(executablePath)} could not be read: {exception.Message}");
		}
		_trayHighResolutionCandidates[key] = new TrayArtworkCandidate(artwork);
		_trayHighResolutionPending.TryRemove(key, out _);
		if (artwork != null)
		{
			PostToShellDispatcher(() =>
			{
				if (!_stopped)
				{
					_trayDirty = true;
					RefreshShellState();
				}
			});
		}
	}

	private sealed class TrayArtworkCandidate(SKImage? image)
	{
		public SKImage? Image { get; } = image;
	}

	private sealed class TrayArtworkDecision(TrayArtworkCandidate candidate, SKImage artwork)
	{
		public TrayArtworkCandidate Candidate { get; } = candidate;

		public SKImage Artwork { get; } = artwork;
	}
}
