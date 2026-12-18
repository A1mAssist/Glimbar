using System;
using System.Net.Http;
using System.Threading.Tasks;
using Glimbar.App;
using SkiaSharp;
using Glimbar.Core.UiSupport;

namespace Glimbar.Services.Integrations;

internal static partial class VideoThumbnailExtractor
{
	private const int BandSampleCount = 24;

	private const byte BlackThreshold = 22;

	private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10L);

	private static readonly HttpClient Client = CreateHttpClient();

	private static readonly object CacheLock = new object();

	private static string _requestedTitle = "";

	private static byte[]? _thumbnailBytes;

	private static DateTime _lastAttemptUtc;

	private static bool _fetchInProgress;

	private static (string Id, byte[] Picture)? _cachedVideo;

	public static byte[]? GetOrRequestThumbnail(string? sourceAppId, string? title, byte[]? existingArtwork, Action ready)
	{
		if (!YouTubeUrlParser.ContainsYouTubeHost(sourceAppId) || string.IsNullOrWhiteSpace(title))
		{
			return null;
		}
		if (existingArtwork != null && !NeedsLargerThumbnail(existingArtwork))
		{
			return null;
		}
		lock (CacheLock)
		{
			if (title == _requestedTitle)
			{
				if (_thumbnailBytes != null)
				{
					return _thumbnailBytes;
				}
				if (_fetchInProgress || DateTime.UtcNow - _lastAttemptUtc < RetryInterval)
				{
					return null;
				}
			}
			_requestedTitle = title;
			_thumbnailBytes = null;
			_lastAttemptUtc = DateTime.UtcNow;
			_fetchInProgress = true;
		}
		Task.Run(async () =>
		{
			byte[]? thumbnail = null;
			try
			{
				thumbnail = await FetchThumbnailAsync(title);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Video picture: " + exception.Message);
			}
			lock (CacheLock)
			{
				_fetchInProgress = false;
				if (title != _requestedTitle)
				{
					return;
				}
				_thumbnailBytes = thumbnail;
			}
			if (thumbnail != null)
			{
				ready();
			}
		});
		return null;
	}

	private static async Task<byte[]?> FetchThumbnailAsync(string title)
	{
		string? videoId = YouTubeUrlParser.ExtractVideoId(FindVideoUrl(title));
		if (videoId == null)
		{
			return null;
		}
		if (_cachedVideo is { } cached && cached.Id == videoId)
			return cached.Picture;
		foreach (string thumbnailUrl in YouTubeUrlParser.BuildWatchUrls(videoId))
		{
			using HttpResponseMessage response = await Client.GetAsync(thumbnailUrl).ConfigureAwait(continueOnCapturedContext: false);
			if (response.IsSuccessStatusCode)
			{
				byte[]? cropped = CropLetterboxBars(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(continueOnCapturedContext: false));
				if (cropped != null)
				{
					_cachedVideo = (videoId, cropped);
					return cropped;
				}
			}
		}
		return null;
	}

	private static bool NeedsLargerThumbnail(byte[] imageBytes)
	{
		try
		{
			using SKData data = SKData.CreateCopy(imageBytes);
			using SKCodec codec = SKCodec.Create(data);
			return codec == null || YouTubeUrlParser.IsWithinLimit(codec.Info.Width, codec.Info.Height);
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			return true;
		}
	}

	private static byte[]? CropLetterboxBars(byte[] imageBytes)
	{
		using SKBitmap original = SKBitmap.Decode(imageBytes);
		if (original == null)
		{
			return null;
		}
		int contentHeight = original.Width * 9 / 16;
		int bandHeight = (original.Height - contentHeight) / 2;
		if (bandHeight < 8 || !IsBlackBand(original, 0, bandHeight) || !IsBlackBand(original, original.Height - bandHeight, original.Height))
		{
			return imageBytes;
		}
		using SKBitmap cropped = new SKBitmap(original.Width, contentHeight);
		if (!original.ExtractSubset(cropped, SKRectI.Create(0, bandHeight, original.Width, contentHeight)))
		{
			return imageBytes;
		}
		using SKImage image = SKImage.FromBitmap(cropped);
		using SKData encoded = image.Encode(SKEncodedImageFormat.Jpeg, 90);
		return encoded?.ToArray() ?? imageBytes;
	}

	private static bool IsBlackBand(SKBitmap bitmap, int top, int bottom)
	{
		for (int index = 0; index < BandSampleCount; index++)
		{
			int x = (int)(((double)index + 0.5) * (double)bitmap.Width / BandSampleCount);
			int y = top + (bottom - top) * (index % 4 + 1) / 5;
			SKColor pixel = bitmap.GetPixel(x, Math.Clamp(y, 0, bitmap.Height - 1));
			if (pixel.Red > BlackThreshold || pixel.Green > BlackThreshold || pixel.Blue > BlackThreshold)
			{
				return false;
			}
		}
		return true;
	}

	private static HttpClient CreateHttpClient()
	{
		HttpClient httpClient = new HttpClient();
		httpClient.Timeout = TimeSpan.FromSeconds(6L);
		httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
		return httpClient;
	}
}
