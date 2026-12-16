using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.App;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

internal sealed class ShelfThumbnailCache : IDisposable
{
	private const int ThumbnailPixels = 192;

	private const int CacheCapacity = 32;

	private const int ThumbnailExtractionTimeoutMs = 5000;

	private readonly object _sync = new object();

	private readonly Dictionary<string, SKImage> _thumbnails = new(StringComparer.OrdinalIgnoreCase);

	private readonly LinkedList<string> _insertionOrder = new LinkedList<string>();

	private readonly Queue<string> _requests = new Queue<string>();

	private readonly HashSet<string> _pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<SKImage> _retired = new List<SKImage>();

	private readonly Dictionary<string, DateTime> _failedAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	private const double RetrySeconds = 10.0;

	private Thread? _worker;

	private bool _disposed;

	public event Action? ThumbnailReady;

	public SKImage? GetOrRequest(string path)
	{
		lock (_sync)
		{
			if (_disposed)
			{
				return null;
			}
			if (_thumbnails.TryGetValue(path, out SKImage? value))
			{
				return value;
			}
			if (_failedAt.TryGetValue(path, out var failedAt) && (DateTime.UtcNow - failedAt).TotalSeconds < RetrySeconds)
			{
				return null;
			}
			_failedAt.Remove(path);
			if (_pending.Add(path))
			{
				_requests.Enqueue(path);
			}
			if (_worker == null)
			{
				_worker = new Thread(LoadThumbnails)
				{
					IsBackground = true,
					Name = "Glimbar shelf thumbnails",
					Priority = ThreadPriority.BelowNormal
				};
				_worker.SetApartmentState(ApartmentState.STA);
				_worker.Start();
			}
			else
			{
				Monitor.PulseAll(_sync);
			}
			return null;
		}
	}

	private void LoadThumbnails()
	{
		while (true)
		{
			string filePath;
			lock (_sync)
			{
				while (_requests.Count == 0 && !_disposed)
				{
					Monitor.Wait(_sync);
				}
				if (_disposed)
				{
					break;
				}
				filePath = _requests.Dequeue();
			}
			SKImage? thumbnail = null;
			var extraction = ShellIconExtractor.GetShellImageWithTimeout(filePath, ThumbnailPixels, ThumbnailPixels, thumbnailOnly: true, ThumbnailExtractionTimeoutMs);
			thumbnail = extraction.Image;
			if (extraction.TimedOut)
			{
				AppLogger.Log($"Shelf thumbnail: Windows did not answer for {System.IO.Path.GetFileName(filePath)} within {ThumbnailExtractionTimeoutMs} ms");
			}
			else if (extraction.Error is { } extractionError)
			{
				AppLogger.Log("Shelf thumbnail: " + extractionError.Message);
			}
			lock (_sync)
			{
				if (_disposed)
				{
					thumbnail?.Dispose();
					break;
				}
				_pending.Remove(filePath);
				if (thumbnail == null)
				{
					_failedAt[filePath] = DateTime.UtcNow;
					continue;
				}
				_thumbnails[filePath] = thumbnail;
				_insertionOrder.AddLast(filePath);
				while (_insertionOrder.Count > CacheCapacity && _insertionOrder.First is { } oldest)
				{
					string value = oldest.Value;
					_insertionOrder.RemoveFirst();
					if (_thumbnails.Remove(value, out SKImage? evicted) && evicted != null)
					{
						_retired.Add(evicted);
					}
				}
			}
			try
			{
				ThumbnailReady?.Invoke();
			}
			catch (Exception handlerError)
			{
				AppLogger.Log("Shelf thumbnail handler: " + handlerError.Message);
			}
		}
	}

	public void DisposeRetiredImages()
	{
		lock (_sync)
		{
			foreach (SKImage item in _retired)
			{
				item.Dispose();
			}
			_retired.Clear();
		}
	}

	public void Dispose()
	{
		lock (_sync)
		{
			_disposed = true;
			Monitor.PulseAll(_sync);
			foreach (SKImage value in _thumbnails.Values)
			{
				value?.Dispose();
			}
			_thumbnails.Clear();
			DisposeRetiredImages();
		}
	}
}
