using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace Glimbar.Services.Updates;

internal static class UpdatePackageDownload
{
	internal static string BuildDownloadUrl(string releaseBaseUrl, VelopackAsset releaseEntry)
	{
		string version = releaseEntry.Version.ToString();
		string fileName = releaseEntry.FileName;
		if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(fileName) ||
			Path.GetFileName(fileName) != fileName)
		{
			throw new InvalidDataException("The update feed contains an invalid package identity.");
		}
		return releaseBaseUrl + Uri.EscapeDataString("v" + version) + "/" + Uri.EscapeDataString(fileName);
	}

	internal static async Task DownloadVerifiedAsync(IFileDownloader downloader, string url, VelopackAsset releaseEntry,
		string localFile, Action<int> progress, double timeoutMinutes, CancellationToken cancelToken)
	{
		ArgumentNullException.ThrowIfNull(downloader);
		ArgumentNullException.ThrowIfNull(releaseEntry);
		ArgumentException.ThrowIfNullOrWhiteSpace(url);
		ArgumentException.ThrowIfNullOrWhiteSpace(localFile);
		ArgumentNullException.ThrowIfNull(progress);
		if (releaseEntry.Size <= 0 || string.IsNullOrWhiteSpace(releaseEntry.SHA256))
			throw new InvalidDataException("The update feed does not contain the package length and SHA-256.");

		string partial = localFile.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ? localFile : localFile + ".partial";
		bool completed = false;
		try
		{
			await downloader.DownloadFile(url, partial, progress, timeout: timeoutMinutes, cancelToken: cancelToken).ConfigureAwait(false);
			cancelToken.ThrowIfCancellationRequested();
			await VerifyAsync(partial, releaseEntry, cancelToken).ConfigureAwait(false);
			cancelToken.ThrowIfCancellationRequested();
			if (!string.Equals(partial, localFile, StringComparison.Ordinal))
				File.Move(partial, localFile, overwrite: true);
			completed = true;
		}
		finally
		{
			if (!completed) TryDelete(partial);
		}
	}

	private static async Task VerifyAsync(string path, VelopackAsset releaseEntry, CancellationToken cancelToken)
	{
		var file = new FileInfo(path);
		if (!file.Exists) throw new InvalidDataException("The update package was not downloaded.");
		if (file.Length != releaseEntry.Size)
			throw new InvalidDataException($"The update package length does not match the feed ({file.Length} != {releaseEntry.Size}).");
		byte[] hash;
		await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
			FileOptions.Asynchronous | FileOptions.SequentialScan))
		{
			hash = await SHA256.HashDataAsync(stream, cancelToken).ConfigureAwait(false);
		}
		if (!Convert.ToHexString(hash).Equals(releaseEntry.SHA256.Trim(), StringComparison.OrdinalIgnoreCase))
			throw new InvalidDataException("The update package SHA-256 does not match the feed.");
	}

	internal static bool IsNotFound(Exception exception, CancellationToken cancelToken)
	{
		if (cancelToken.IsCancellationRequested) return false;
		for (Exception? current = exception; current is not null; current = current.InnerException)
		{
			if (current is HttpRequestException { StatusCode: HttpStatusCode.NotFound }) return true;
		}
		return false;
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path)) File.Delete(path);
		}
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}
}
