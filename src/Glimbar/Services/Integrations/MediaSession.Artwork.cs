using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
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

	private static async Task<byte[]?> ReadThumbnailBytes(IRandomAccessStreamReference reference, CancellationToken token)
	{
		for (int attempt = 0; attempt < 2; attempt++)
		{
			try
			{
				using IRandomAccessStreamWithContentType thumbnailStream = await reference.OpenReadAsync().AsTask().WaitAsync(_commandTimeout, token);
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
			catch (Exception readError)
			{
				AppLogger.Log("Thumbnail read failed: " + readError.Message);
			}
		}
		return null;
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
