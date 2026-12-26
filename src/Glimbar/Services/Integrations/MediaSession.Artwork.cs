using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Windows.Storage.Streams;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession
{
	public byte[]? ArtworkBytes
	{
		get
		{
			lock (_artworkLock)
			{
				return _artworkBytes;
			}
		}
	}

	public bool TryTakeUpdatedArtwork(ref int lastSeenVersion, out SKImage? artwork)
	{
		lock (_artworkLock)
		{
			artwork = null;
			if (lastSeenVersion == _artworkVersion)
			{
				return false;
			}
			lastSeenVersion = _artworkVersion;
			artwork = _artwork;
			_artwork = null;
			return true;
		}
	}

	// Register the request in the same critical section as its metadata. A superseded
	// worker must not publish, clear the new cover or arm a retry for its successor.
	private sealed record ArtworkRequest(int Version, string? NetEaseUrl)
	{
		internal readonly CancellationTokenSource Stop = new();
	}

	private void CancelArtworkLoad()
	{
		if (_artworkLoad is not { } request) return;
		_artworkLoad = null;
		_ = request.Stop.CancelAsync();
	}

	private Task StartArtworkLoad(Func<CancellationToken, Task<byte[]?>> read, string? netEaseUrl = null)
	{
		CancelArtworkLoad();
		var request = _artworkLoad = new ArtworkRequest(_artworkRefreshVersion, netEaseUrl);
		MediaSnapshot track = Snapshot;
		long eventAt = _propertyEventAt;
		int generation = _refreshGeneration;
		return Task.Run(async () =>
		{
			using var stop = request.Stop;
			SKImage? image = null;
			byte[]? bytes = null;
			bool retry = false;
			bool changed = false;
			try
			{
				if (stop.IsCancellationRequested) return;
				bytes = await read(stop.Token).ConfigureAwait(false);
				if (stop.IsCancellationRequested) return;
				if (bytes is not null)
				{
					bytes = VideoThumbnailExtractor.GetOrRequestThumbnail(track.AppId, track.Title, bytes, () =>
					{
						if (!IsTrackIdentityChange(Snapshot, track.AppId, track.Title, track.Artist))
							ScheduleRefresh(refreshArtwork: true);
					}) ?? bytes;
				}
				// Compare and decode off the render and transport locks.
				changed = !ArtworkMatches(ArtworkBytes, bytes);
				if (changed && bytes is not null) image = DecodeThumbnail(bytes);
				retry = bytes is null && netEaseUrl is not null;
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
			catch (Exception exception)
			{
				if (stop.IsCancellationRequested) return;
				AppLogger.Log("Thumbnail refresh failed: " + exception.Message);
				bytes = null;
				changed = ArtworkBytes != null;
				retry = true;
			}

			lock (_snapshotLock)
			{
				if (!ReferenceEquals(request, _artworkLoad))
				{
					image?.Dispose();
					return;
				}
				_artworkLoad = null;
				if (changed) StoreArtwork(image, bytes);
				if (retry)
				{
					if (netEaseUrl != null) _neteaseArtworkLoadedUrl = "";
					TimeSpan delay = TransitionTimings.RefreshDelays[0];
					_artworkRetryNotBefore = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * delay.TotalSeconds);
					ScheduleErrorRetry(delay);
				}
				else
				{
					_artworkRefreshSeen = request.Version;
					if (netEaseUrl != null) _neteaseArtworkLoadedUrl = netEaseUrl;
				}
				if (!changed && !Snapshot.ArtworkPending) return;
				Snapshot = Snapshot with { ArtworkVersion = _artworkVersion, ArtworkPending = false };
			}
			try { SnapshotChanged?.Invoke(); }
			catch (Exception error) { AppLogger.Log("Media artwork notification: " + error.Message); }
			if (eventAt != 0)
				AppLogger.Log($"Media event {generation}: cover={Stopwatch.GetElapsedTime(eventAt).TotalMilliseconds:F2} ms, available={bytes != null}, changed={changed}");
		});
	}

	private static async Task<byte[]?> ReadThumbnailBytes(IRandomAccessStreamReference? reference, CancellationToken token)
	{
		if (reference is null) return null;
		for (int attempt = 0; ; attempt++)
		{
			try
			{
				using IRandomAccessStreamWithContentType thumbnailStream = await reference.OpenReadAsync().AsTask(token).WaitAsync(_commandTimeout, token);
				using Stream stream = thumbnailStream.AsStreamForRead();
				using MemoryStream buffer = new MemoryStream();
				await stream.CopyToAsync(buffer, token).WaitAsync(_commandTimeout, token);
				if (buffer.Length == 0L)
				{
					throw new IOException("empty thumbnail stream");
				}
				return buffer.ToArray();
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception exception) when (attempt == 0)
			{
				AppLogger.Log("Thumbnail retry: " + exception.Message);
				await Task.Delay(200, token);
			}
		}
	}

	private static SKImage? DecodeThumbnail(byte[] bytes)
	{
		try
		{
			using SKData data = SKData.CreateCopy(bytes);
			using SKCodec codec = SKCodec.Create(data);
			if (codec == null)
			{
				return null;
			}
			using SKBitmap? bitmap = ImageScaler.DecodeScaled(codec, _artworkMaxSize);
			return (bitmap == null) ? null : SKImage.FromBitmap(bitmap);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Thumbnail decode failed: " + exception.Message);
			return null;
		}
	}

	private static bool ArtworkMatches(byte[]? previous, byte[]? next) =>
		ReferenceEquals(previous, next) || (previous is not null && next is not null && previous.AsSpan().SequenceEqual(next));

	private void StoreArtwork(SKImage? image, byte[]? bytes)
	{
		lock (_artworkLock)
		{
			_artworkBytes = bytes;
			_artwork?.Dispose();
			_artwork = image;
			_artworkVersion++;
		}
	}
}
