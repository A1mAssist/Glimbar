using System;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Glimbar.Services.Updates;

// GitHub's release API allows only 60 anonymous requests per hour per IP. The public
// release download endpoints do not share that quota.
internal sealed class GitHubReleaseSource : IUpdateSource
{
	internal const string LatestFeedUrl = "https://github.com/A1mAssist/Glimbar/releases/latest/download/releases.win.json";

	internal const string ReleaseDownloadBaseUrl = "https://github.com/A1mAssist/Glimbar/releases/download/";

	internal static readonly TimeSpan DefaultFeedTimeout = TimeSpan.FromSeconds(15);

	private readonly IFileDownloader _downloader;
	private readonly double _feedTimeoutMinutes;
	private readonly double _downloadTimeoutMinutes;

	internal GitHubReleaseSource(IFileDownloader? downloader = null, TimeSpan? feedTimeout = null, double downloadTimeoutMinutes = 30)
	{
		_downloader = downloader ?? new HttpClientFileDownloader();
		_feedTimeoutMinutes = (feedTimeout ?? DefaultFeedTimeout).TotalMinutes;
		_downloadTimeoutMinutes = downloadTimeoutMinutes;
	}

	public async Task<VelopackAssetFeed> GetReleaseFeed(
		IVelopackLogger logger,
		string? appId,
		string channel,
		Guid? stagingId = null,
		VelopackAsset? latestLocalRelease = null)
	{
		logger.Info("Downloading the update feed from " + LatestFeedUrl + ".");
		string json = await _downloader.DownloadString(LatestFeedUrl, timeout: _feedTimeoutMinutes).ConfigureAwait(false);
		return VelopackAssetFeed.FromJson(json);
	}

	public Task DownloadReleaseEntry(
		IVelopackLogger logger,
		VelopackAsset releaseEntry,
		string localFile,
		Action<int> progress,
		CancellationToken cancelToken = default)
	{
		ArgumentNullException.ThrowIfNull(releaseEntry);
		ArgumentException.ThrowIfNullOrWhiteSpace(localFile);
		string url = BuildDownloadUrl(releaseEntry);
		logger.Info("Downloading update package from " + url + ".");
		return UpdatePackageDownload.DownloadVerifiedAsync(_downloader, url, releaseEntry, localFile, progress,
			_downloadTimeoutMinutes, cancelToken);
	}

	internal static string BuildDownloadUrl(VelopackAsset releaseEntry) =>
		UpdatePackageDownload.BuildDownloadUrl(ReleaseDownloadBaseUrl, releaseEntry);
}
