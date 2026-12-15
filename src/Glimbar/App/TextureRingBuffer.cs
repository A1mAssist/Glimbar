using System;
using System.Threading;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace Glimbar.App;

// One decoding thread writes the tail. The presenter owns its last displayed slot until the next dequeue.
internal sealed class TextureRingBuffer : IDisposable
{
	private readonly Lock _sync = new();

	private readonly ID3D11Texture2D[] _textures;

	private readonly long[] _timestamps;

	private int _head;

	private int _count;

	private int _presentedIndex = -1;

	private bool _disposed;

	public int Width { get; }

	public int Height { get; }

	public int GetCapacity()
	{
		return _textures.Length;
	}

	public TextureRingBuffer(ID3D11Device device, int capacity, int width, int height, bool useNv12 = false)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
		Width = width;
		Height = height;
		_textures = new ID3D11Texture2D[capacity];
		_timestamps = new long[capacity];
		Texture2DDescription description = new Texture2DDescription
		{
			Width = (uint)width,
			Height = (uint)height,
			MipLevels = 1u,
			ArraySize = 1u,
			Format = (useNv12 ? Format.NV12 : Format.B8G8R8A8_UNorm),
			SampleDescription = new SampleDescription(1u, 0u),
			Usage = ResourceUsage.Default,
			BindFlags = (useNv12 ? BindFlags.RenderTarget : (BindFlags.ShaderResource | BindFlags.RenderTarget))
		};
		try
		{
			for (int index = 0; index < capacity; index++)
				_textures[index] = device.CreateTexture2D(in description);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public int GetCount()
	{
		lock (_sync)
		{
			return _count;
		}
	}

	public (int Index, ID3D11Texture2D Texture)? GetWriteSlot()
	{
		lock (_sync)
		{
			if (_disposed)
			{
				return null;
			}
			int nextIndex = (_head + _count) % _textures.Length;
			if (_count >= _textures.Length || nextIndex == _presentedIndex)
			{
				return null;
			}
			return (nextIndex, _textures[nextIndex]);
		}
	}

	public void PublishFrame(int index, long timestamp)
	{
		lock (_sync)
		{
			_timestamps[index] = timestamp;
			_count++;
		}
	}

	public bool TryPeekTimestamp(out long timestamp)
	{
		lock (_sync)
		{
			timestamp = ((_count > 0) ? _timestamps[_head] : 0);
			return _count > 0;
		}
	}

	public (ID3D11Texture2D Texture, long Time)? DequeueFrame()
	{
		lock (_sync)
		{
			if (_count == 0)
			{
				return null;
			}
			_presentedIndex = _head;
			_head = (_head + 1) % _textures.Length;
			_count--;
			return (_textures[_presentedIndex], _timestamps[_presentedIndex]);
		}
	}

	public void SkipFrame()
	{
		lock (_sync)
		{
			if (_count != 0)
			{
				_head = (_head + 1) % _textures.Length;
				_count--;
			}
		}
	}

	public bool TryReadDisplayedFrame(Action<ID3D11Texture2D> readFrame)
	{
		lock (_sync)
		{
			if (_disposed || _presentedIndex < 0)
			{
				return false;
			}
			readFrame(_textures[_presentedIndex]);
			return true;
		}
	}

	public void Dispose()
	{
		lock (_sync)
		{
			if (_disposed) return;
			_disposed = true;
			_count = 0;
			foreach (var texture in _textures) texture?.Dispose();
		}
	}
}
