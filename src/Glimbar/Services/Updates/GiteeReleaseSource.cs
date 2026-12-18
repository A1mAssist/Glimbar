using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Glimbar.Services.Updates;

internal sealed class GiteeReleaseSource : IUpdateSource
{
	internal const string ReleasesApiUrl = "https://gitee.com/api/v5/repos/A1mAssist/Glimbar/releases?per_page=100&direction=desc";

	internal const string ReleaseDownloadBaseUrl = "https://gitee.com/A1mAssist/Glimbar/releases/download/";

	internal const string FeedFileName = "releases.win.json";

	private readonly IFileDownloader _downloader;
	private readonly double _feedTimeoutMinutes;
	private readonly double _downloadTimeoutMinutes;
	private readonly ConcurrentDictionary<string, string> _attachmentUrls = new(StringComparer.OrdinalIgnoreCase);

	internal GiteeReleaseSource(IFileDownloader? downloader = null, TimeSpan? feedTimeout = null, double downloadTimeoutMinutes = 30)
	{
		_downloader = downloader ?? new HttpClientFileDownloader();
		_feedTimeoutMinutes = (feedTimeout ?? GitHubReleaseSource.DefaultFeedTimeout).TotalMinutes;
		_downloadTimeoutMinutes = downloadTimeoutMinutes;
	}

	public async Task<VelopackAssetFeed> GetReleaseFeed(
		IVelopackLogger logger,
		string? appId,
		string channel,
		Guid? stagingId = null,
		VelopackAsset? latestLocalRelease = null)
	{
		logger.Info("Listing Gitee releases from " + ReleasesApiUrl + ".");
		string json = await _downloader.DownloadString(ReleasesApiUrl, timeout: _feedTimeoutMinutes).ConfigureAwait(false);
		GiteeRelease release = SelectRelease(json)
			?? throw new InvalidDataException("Gitee has no stable Glimbar release with a releases.win.json asset.");
		logger.Info($"Downloading the update feed from Gitee release {release.TagName}: {release.FeedUrl}.");
		string feedJson = await _downloader.DownloadString(release.FeedUrl, timeout: _feedTimeoutMinutes).ConfigureAwait(false);
		VelopackAssetFeed feed = VelopackAssetFeed.FromJson(feedJson);
		RememberAttachments(release);
		return feed;
	}

	public async Task DownloadReleaseEntry(
		IVelopackLogger logger,
		VelopackAsset releaseEntry,
		string localFile,
		Action<int> progress,
		CancellationToken cancelToken = default)
	{
		ArgumentNullException.ThrowIfNull(releaseEntry);
		ArgumentException.ThrowIfNullOrWhiteSpace(localFile);
		string primaryUrl = BuildDownloadUrl(releaseEntry);
		logger.Info("Downloading update package from " + primaryUrl + ".");
		try
		{
			await UpdatePackageDownload.DownloadVerifiedAsync(_downloader, primaryUrl, releaseEntry, localFile, progress,
				_downloadTimeoutMinutes, cancelToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (UpdatePackageDownload.IsNotFound(exception, cancelToken))
		{
			string key = AttachmentKey(releaseEntry.Version.ToString(), releaseEntry.FileName);
			if (!_attachmentUrls.TryGetValue(key, out string? fallbackUrl) ||
				string.IsNullOrWhiteSpace(fallbackUrl) ||
				fallbackUrl.Equals(primaryUrl, StringComparison.OrdinalIgnoreCase))
				throw;
			logger.Info($"Gitee returned 404 for {primaryUrl}; retrying attachment URL {fallbackUrl}.");
			await UpdatePackageDownload.DownloadVerifiedAsync(_downloader, fallbackUrl, releaseEntry, localFile, progress,
				_downloadTimeoutMinutes, cancelToken).ConfigureAwait(false);
		}
	}

	internal static GiteeRelease? SelectRelease(string json)
	{
		using JsonDocument document = JsonDocument.Parse(json);
		if (document.RootElement.ValueKind != JsonValueKind.Array)
			throw new InvalidDataException("Gitee returned an invalid release list.");
		GiteeRelease? best = null;
		foreach (JsonElement item in document.RootElement.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.Object) continue;
			if (item.TryGetProperty("prerelease", out JsonElement prerelease) && prerelease.ValueKind == JsonValueKind.True) continue;
			string? tag = GetString(item, "tag_name");
			if (!UpdateSourceRules.TryParseStableVersion(tag, out string? version)) continue;
			if (!item.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array) continue;
			string? feedUrl = null;
			var attachmentUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (JsonElement asset in assets.EnumerateArray())
			{
				if (asset.ValueKind != JsonValueKind.Object) continue;
				string? name = GetString(asset, "name");
				string? url = GetString(asset, "browser_download_url");
				if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;
				attachmentUrls[name] = url;
				if (name.Equals(FeedFileName, StringComparison.Ordinal)) feedUrl = url;
			}
			if (feedUrl is null) continue;
			if (best is not null && (UpdateSourceRules.CompareVersions(version, best.Version) ?? 0) <= 0) continue;
			best = new GiteeRelease(tag!, version!, feedUrl, attachmentUrls);
		}
		return best;
	}

	internal static string BuildDownloadUrl(VelopackAsset releaseEntry) =>
		UpdatePackageDownload.BuildDownloadUrl(ReleaseDownloadBaseUrl, releaseEntry);

	private static string? GetString(JsonElement element, string name) =>
		element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;

	private void RememberAttachments(GiteeRelease release)
	{
		foreach (var pair in release.Attachments)
			_attachmentUrls[AttachmentKey(release.Version, pair.Key)] = pair.Value;
	}

	private static string AttachmentKey(string version, string fileName) => version + "\n" + fileName;

	internal sealed record GiteeRelease(string TagName, string Version, string FeedUrl,
		IReadOnlyDictionary<string, string> Attachments);
}
