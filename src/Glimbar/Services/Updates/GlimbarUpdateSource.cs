using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Glimbar.Services.Updates;

internal sealed class GlimbarUpdateSource : IUpdateSource
{
	internal static readonly TimeSpan DefaultAutoSourceTimeout = TimeSpan.FromSeconds(15);

	private readonly IUpdateSource _github;
	private readonly IUpdateSource _gitee;
	private readonly Func<UpdateSourceKind> _preference;
	private readonly TimeSpan _autoTimeout;
	private readonly object _gate = new();
	private UpdateSourceKind? _preferredSource;

	internal GlimbarUpdateSource(IUpdateSource? github = null, IUpdateSource? gitee = null,
		Func<UpdateSourceKind>? preference = null, TimeSpan? autoTimeout = null)
	{
		_github = github ?? new GitHubReleaseSource();
		_gitee = gitee ?? new GiteeReleaseSource();
		_preference = preference ?? (() => GlimbarUpdateService.CurrentUpdateSource);
		_autoTimeout = autoTimeout ?? DefaultAutoSourceTimeout;
	}

	public Task<VelopackAssetFeed> GetReleaseFeed(
		IVelopackLogger logger,
		string? appId,
		string channel,
		Guid? stagingId = null,
		VelopackAsset? latestLocalRelease = null)
	{
		return _preference() switch
		{
			UpdateSourceKind.GitHub => FetchSingleAsync(UpdateSourceKind.GitHub, logger, appId, channel, stagingId, latestLocalRelease),
			UpdateSourceKind.Gitee => FetchSingleAsync(UpdateSourceKind.Gitee, logger, appId, channel, stagingId, latestLocalRelease),
			_ => FetchAutoAsync(logger, appId, channel, stagingId, latestLocalRelease)
		};
	}

	public async Task DownloadReleaseEntry(
		IVelopackLogger logger,
		VelopackAsset releaseEntry,
		string localFile,
		Action<int> progress,
		CancellationToken cancelToken = default)
	{
		ArgumentNullException.ThrowIfNull(releaseEntry);
		UpdateSourceKind preference = _preference();
		if (preference == UpdateSourceKind.GitHub)
		{
			await _github.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken).ConfigureAwait(false);
			return;
		}
		if (preference == UpdateSourceKind.Gitee)
		{
			await _gitee.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken).ConfigureAwait(false);
			return;
		}

		UpdateSourceKind first = PreferredSource();
		UpdateSourceKind second = first == UpdateSourceKind.Gitee ? UpdateSourceKind.GitHub : UpdateSourceKind.Gitee;
		try
		{
			await SourceFor(first).DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken).ConfigureAwait(false);
		}
		catch (Exception firstError) when (!cancelToken.IsCancellationRequested)
		{
			logger.Warn($"Downloading the update from {first} failed: {firstError.Message}. Trying {second}.");
			try
			{
				await SourceFor(second).DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken).ConfigureAwait(false);
			}
			catch (Exception secondError) when (!cancelToken.IsCancellationRequested)
			{
				throw new AggregateException("Could not download the update from GitHub or Gitee.", firstError, secondError);
			}
		}
	}

	private async Task<VelopackAssetFeed> FetchSingleAsync(UpdateSourceKind kind, IVelopackLogger logger,
		string? appId, string channel, Guid? stagingId, VelopackAsset? latestLocalRelease)
	{
		VelopackAssetFeed feed = await SourceFor(kind).GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease).ConfigureAwait(false);
		RememberSource(kind);
		return feed;
	}

	private async Task<VelopackAssetFeed> FetchAutoAsync(IVelopackLogger logger,
		string? appId, string channel, Guid? stagingId, VelopackAsset? latestLocalRelease)
	{
		Task<FeedResult> githubTask = FetchCandidateAsync(UpdateSourceKind.GitHub, logger, appId, channel, stagingId, latestLocalRelease);
		Task<FeedResult> giteeTask = FetchCandidateAsync(UpdateSourceKind.Gitee, logger, appId, channel, stagingId, latestLocalRelease);
		FeedResult[] results = await Task.WhenAll(githubTask, giteeTask).ConfigureAwait(false);
		FeedResult github = results.First(result => result.Kind == UpdateSourceKind.GitHub);
		FeedResult gitee = results.First(result => result.Kind == UpdateSourceKind.Gitee);
		if (github.Feed is null && gitee.Feed is null)
			throw new InvalidOperationException("Could not check GitHub or Gitee for updates.", new AggregateException(github.Error!, gitee.Error!));

		VelopackAsset? githubAsset = HighestFullAsset(github.Feed);
		VelopackAsset? giteeAsset = HighestFullAsset(gitee.Feed);
		UpdateSourceKind? winner = UpdateSourceRules.ChooseAutoWinner(giteeAsset?.Version.ToString(), githubAsset?.Version.ToString());
		FeedResult chosen;
		if (winner == UpdateSourceKind.GitHub && github.Feed is not null) chosen = github;
		else if (winner == UpdateSourceKind.Gitee && gitee.Feed is not null) chosen = gitee;
		else chosen = gitee.Feed is not null ? gitee : github;
		RememberSource(chosen.Kind);
		logger.Info($"Auto update source selected {chosen.Kind} (Gitee {giteeAsset?.Version.ToString() ?? "unavailable"}, GitHub {githubAsset?.Version.ToString() ?? "unavailable"}).");
		return chosen.Feed!;
	}

	private async Task<FeedResult> FetchCandidateAsync(UpdateSourceKind kind, IVelopackLogger logger,
		string? appId, string channel, Guid? stagingId, VelopackAsset? latestLocalRelease)
	{
		Task<VelopackAssetFeed> fetch = SourceFor(kind).GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);
		try
		{
			VelopackAssetFeed feed = await fetch.WaitAsync(_autoTimeout).ConfigureAwait(false);
			return new FeedResult(kind, feed, null);
		}
		catch (Exception exception)
		{
			if (!fetch.IsCompleted) Observe(fetch);
			logger.Warn($"{kind} update feed failed: {exception.Message}");
			return new FeedResult(kind, null, exception);
		}
	}

	private static VelopackAsset? HighestFullAsset(VelopackAssetFeed? feed)
	{
		VelopackAsset? highest = null;
		if (feed?.Assets is null) return null;
		foreach (VelopackAsset asset in feed.Assets)
		{
			if (asset.Type != VelopackAssetType.Full) continue;
			if (highest is null || asset.Version > highest.Version) highest = asset;
		}
		return highest;
	}

	private static void Observe(Task task) =>
		_ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
			TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

	private IUpdateSource SourceFor(UpdateSourceKind kind) => kind == UpdateSourceKind.Gitee ? _gitee : _github;

	private void RememberSource(UpdateSourceKind kind)
	{
		lock (_gate) _preferredSource = kind;
	}

	private UpdateSourceKind PreferredSource()
	{
		lock (_gate) return _preferredSource ?? UpdateSourceKind.Gitee;
	}

	private sealed record FeedResult(UpdateSourceKind Kind, VelopackAssetFeed? Feed, Exception? Error);
}
