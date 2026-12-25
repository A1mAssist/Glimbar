using System;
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
	// Workers only extract. The shell dispatcher publishes candidates for the active size.
	private readonly Dictionary<string, TrayArtworkCandidate> _trayHighResolutionCandidates = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<(string Path, int Size)> _trayHighResolutionPending = new();
	// Decisions belong to one immutable live SKImage. A new tray state is checked again.
	private readonly ConditionalWeakTable<SKImage, TrayArtworkDecision> _trayArtworkDecisions = new();

	private SKImage ResolveTrayArtwork(SKImage live, string executablePath)
	{
		int targetSize = GetLargeIconSize();
		if (live.Width != live.Height || targetSize <= live.Width || executablePath.Length == 0)
		{
			return live;
		}
		if (!_trayHighResolutionCandidates.TryGetValue(executablePath, out TrayArtworkCandidate? candidate))
		{
			if (_trayHighResolutionPending.Add((executablePath, targetSize)))
			{
				StartTrayArtworkWorker(executablePath, targetSize);
			}
			// A new extraction runs for the requested size. Keep an already matched image of this
			// very same tray state until then, not an unverified or outdated executable icon.
			if (_trayArtworkDecisions.TryGetValue(live, out var prior) && prior.Candidate.Path == executablePath)
				return prior.Artwork;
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
		_trayArtworkDecisions.AddOrUpdate(live, decision);
		return decision.Artwork;
	}

	private void StartTrayArtworkWorker(string executablePath, int targetSize)
	{
		Thread worker = new(() => LoadTrayArtwork(executablePath, targetSize))
		{
			IsBackground = true,
			Name = "Glimbar tray artwork",
			Priority = ThreadPriority.BelowNormal
		};
		worker.SetApartmentState(ApartmentState.STA);
		worker.Start();
	}

	private void LoadTrayArtwork(string executablePath, int targetSize)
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
		PostToShellDispatcher(() =>
		{
			_trayHighResolutionPending.Remove((executablePath, targetSize));
			if (_stopped || targetSize != GetLargeIconSize())
			{
				artwork?.Dispose();
				return;
			}
			_trayHighResolutionCandidates[executablePath] = new TrayArtworkCandidate(executablePath, artwork);
			if (artwork == null || _trayDirty) return;
			_trayDirty = true;
			PostToShellDispatcher(RefreshShellState);
		});
	}

	private sealed class TrayArtworkCandidate(string path, SKImage? image)
	{
		public string Path { get; } = path;
		public SKImage? Image { get; } = image;
	}

	private sealed class TrayArtworkDecision(TrayArtworkCandidate candidate, SKImage artwork)
	{
		public TrayArtworkCandidate Candidate { get; } = candidate;

		public SKImage Artwork { get; } = artwork;
	}
}
