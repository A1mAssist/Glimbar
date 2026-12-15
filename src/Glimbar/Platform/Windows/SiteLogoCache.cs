using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;
using Glimbar.Core.UiSupport;
using IconCandidate = Glimbar.Core.UiSupport.FaviconSelector.IconCandidate;

namespace Glimbar.Platform.Windows;

internal static class SiteLogoCache
{
	private const int PageLimit = 800000;

	private const int ImageLimit = 2000000;

	private const int MaxCandidates = 6;

	private const int TargetSize = 96;

	private const int MaxStoredSize = 128;

	public const int MinimumSize = 48;

	private static readonly HttpClient Client = CreateClient();

	public static string GetCacheDirectory()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "webicons");
	}

	private static HttpClient CreateClient()
	{
		HttpClient httpClient = new HttpClient(new SocketsHttpHandler
		{
			AutomaticDecompression = DecompressionMethods.All,
			ConnectTimeout = TimeSpan.FromSeconds(5L),
			UseCookies = false
		});
		httpClient.Timeout = TimeSpan.FromSeconds(8L);
		httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
		return httpClient;
	}

	public static async Task<string?> FetchLargerIconAsync(string address, int currentSize, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		if (!Uri.TryCreate(address, UriKind.Absolute, out var pageUri) || pageUri.Scheme is not ("http" or "https"))
			return null;
		List<IconCandidate> candidates = new List<IconCandidate>();
		try
		{
			using HttpResponseMessage response = await Client.GetAsync(pageUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			if (response.IsSuccessStatusCode)
			{
				Uri? uri = response.RequestMessage?.RequestUri ?? pageUri;
				string html = await ReadTextAsync(response, PageLimit, cancellationToken);
				candidates.AddRange(FaviconSelector.SelectFromHtml(html, uri));
				if (FaviconSelector.FindManifestUri(html, uri) is Uri manifestUri &&
					await TryReadManifestAsync(manifestUri, cancellationToken) is string manifest)
					candidates.AddRange(FaviconSelector.SelectFromManifest(manifest, manifestUri));
				pageUri = uri;
			}
		}
		catch (Exception exception) when (IsDownloadFailure(exception, cancellationToken))
		{
			AppLogger.Log($"Site logo: {pageUri.Host} page unreachable ({exception.Message})");
		}
		candidates.AddRange(FaviconSelector.GetFallbackIcons(pageUri));
		SKBitmap? best = null;
		try
		{
			foreach (var candidate in candidates.OrderByDescending(icon => icon.Score).DistinctBy(icon => icon.Url).Take(MaxCandidates))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var bitmap = await DownloadIconAsync(candidate.Url, cancellationToken);
				if (bitmap is null) continue;
				if (best is not null && IconSize(best) >= IconSize(bitmap))
				{
					bitmap.Dispose();
					continue;
				}
				best?.Dispose();
				best = bitmap;
				if (IconSize(best) >= TargetSize) break;
			}
			cancellationToken.ThrowIfCancellationRequested();
			return best is not null && IconSize(best) > currentSize ? SavePng(best, pageUri.Host) : null;
		}
		finally
		{
			best?.Dispose();
		}
	}

	private static int IconSize(SKBitmap image) => Math.Min(image.Width, image.Height);

	private static bool IsDownloadFailure(Exception error, CancellationToken cancellationToken) =>
		error is HttpRequestException or IOException || error is OperationCanceledException && !cancellationToken.IsCancellationRequested;

	private static async Task<string?> TryReadManifestAsync(Uri uri, CancellationToken cancellationToken)
	{
		try
		{
			using HttpResponseMessage response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			return (!response.IsSuccessStatusCode) ? null : (await ReadTextAsync(response, PageLimit, cancellationToken));
		}
		catch (Exception exception) when (IsDownloadFailure(exception, cancellationToken))
		{
			return null;
		}
	}

	private static async Task<SKBitmap?> DownloadIconAsync(Uri uri, CancellationToken cancellationToken)
	{
		try
		{
			using HttpResponseMessage response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > ImageLimit)
			{
				return null;
			}
			byte[] bytes = await ReadBytesAsync(response, ImageLimit, cancellationToken);
			if (bytes.Length == 0)
			{
				return null;
			}
			SKBitmap decoded = SKBitmap.Decode(bytes);
			if (decoded == null || decoded.Width < 8 || decoded.Height < 8)
			{
				decoded?.Dispose();
				return null;
			}
			return decoded;
		}
		catch (Exception exception) when (IsDownloadFailure(exception, cancellationToken))
		{
			return null;
		}
	}

	private static string? SavePng(SKBitmap original, string host)
	{
		try
		{
			float scale = MathF.Min(1f, (float)MaxStoredSize / Math.Max(original.Width, original.Height));
			var size = new SKImageInfo(Math.Max(1, (int)MathF.Round(original.Width * scale)), Math.Max(1, (int)MathF.Round(original.Height * scale)));
			using var thumbnail = scale < 1 ? original.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell)) : original.Copy();
			if (thumbnail == null) return null;
			using var image = SKImage.FromBitmap(thumbnail);
			using var png = image.Encode(SKEncodedImageFormat.Png, 100);
			if (png == null) return null;
			string directory = GetCacheDirectory();
			Directory.CreateDirectory(directory);
			string path = Path.Combine(directory, $"{host.Replace(':', '_')}-logo-{Guid.NewGuid():N}.png");
			using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
			png.SaveTo(target);
			return path;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			AppLogger.Log("Site logo not saved: " + error.Message);
			return null;
		}
	}

	private static async Task<string> ReadTextAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
	{
		byte[] bytes = await ReadBytesAsync(response, limit, cancellationToken);
		return Encoding.UTF8.GetString(bytes);
	}

	private static async Task<byte[]> ReadBytesAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
	{
		await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
		using var data = new MemoryStream();
		byte[] buffer = new byte[16 * 1024];
		while (data.Length < limit)
		{
			int remaining = (int)Math.Min(buffer.Length, limit - data.Length);
			int count = await stream.ReadAsync(buffer.AsMemory(0, remaining), cancellationToken);
			if (count == 0) break;
			data.Write(buffer, 0, count);
		}
		return data.ToArray();
	}
}
