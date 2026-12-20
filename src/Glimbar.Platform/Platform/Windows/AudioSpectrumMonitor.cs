using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Glimbar.Platform.Windows;

/// <summary>
/// Captures the Windows output mix through WASAPI loopback while media is
/// playing, and publishes six FFT-derived bands. Capture runs on its own worker,
/// survives brief track-switch gaps, and stops after playback or requests cease.
/// </summary>
internal sealed class AudioSpectrumMonitor : IDisposable
{
	public const int BandCount = SpectrumAnalyzer.BandCount;

	// 20 ms packets keep the analyser responsive without a busy loop.
	private const int CaptureBufferMilliseconds = 20;
	private const double StaleDataSeconds = 1.0;
	private const double RetryDelaySeconds = 1.5;
	private const double IdleTimeoutSeconds = 1.5;
	private const double ActiveGraceSeconds = 0.45;
	private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

	private readonly object _gate = new();
	private readonly float[] _bands = new float[BandCount];
	private readonly AutoResetEvent _wake = new(false);
	private Thread? _worker;
	private bool _disposed;
	private bool _desiredActive;
	private bool _hasData;
	private bool _restartRequested;
	private bool _failureLogged;
	private bool _idleStopped;
	private int _decodeErrorLogged;
	private long _lastPublishTimestamp;
	private long _lastRequestTimestamp;
	private long _activeUntilTimestamp;
	private long _nextStartTimestamp;
	private int _generation;

	public void Update(bool active)
	{
		bool signal = false;
		lock (_gate)
		{
			if (_disposed) return;
			bool changed = active != _desiredActive;
			if (active)
			{
				long now = Stopwatch.GetTimestamp();
				_lastRequestTimestamp = now;
				_activeUntilTimestamp = now + (long)(Stopwatch.Frequency * ActiveGraceSeconds);
				_desiredActive = true;
				if (_idleStopped)
				{
					_idleStopped = false;
					signal = true;
				}
				if (changed)
				{
					_nextStartTimestamp = 0;
					signal = true;
				}
				if (_worker == null)
				{
					_worker = new Thread(WorkerLoop)
					{
						IsBackground = true,
						Name = "Glimbar audio spectrum"
					};
					_worker.Start();
					signal = true;
				}
			}
			else if (changed)
			{
				_desiredActive = false;
				signal = true;
			}
		}
		if (signal) _wake.Set();
	}

	public bool TryCopyBands(Span<float> destination)
	{
		lock (_gate)
		{
			if (!_desiredActive || !_hasData) return false;
			if (Stopwatch.GetElapsedTime(_lastPublishTimestamp).TotalSeconds > StaleDataSeconds) return false;
			int count = Math.Min(destination.Length, BandCount);
			_bands.AsSpan(0, count).CopyTo(destination);
			for (int i = count; i < destination.Length; i++) destination[i] = 0f;
			return true;
		}
	}

	private void WorkerLoop()
	{
		LowLatencyLoopbackCapture? capture = null;
		while (true)
		{
			bool active;
			bool disposed;
			lock (_gate)
			{
				disposed = _disposed;
				long now = Stopwatch.GetTimestamp();
				if (_desiredActive && _lastRequestTimestamp != 0
					&& Stopwatch.GetElapsedTime(_lastRequestTimestamp).TotalSeconds > IdleTimeoutSeconds)
				{
					_idleStopped = true;
				}
				active = !_idleStopped && (_desiredActive || now < _activeUntilTimestamp);
			}
			if (disposed) break;
			if (!active)
			{
				StopCapture(ref capture);
				ClearPublished();
				_wake.WaitOne();
				continue;
			}
			bool restart;
			lock (_gate)
			{
				restart = _restartRequested;
				_restartRequested = false;
			}
			if (restart) StopCapture(ref capture);
			if (capture == null)
			{
				long nextStart;
				lock (_gate) nextStart = _nextStartTimestamp;
				if (Stopwatch.GetTimestamp() < nextStart)
				{
					_wake.WaitOne(50);
					continue;
				}
				try
				{
					StartCapture(out capture);
					_failureLogged = false;
				}
				catch (Exception exception)
				{
					StopCapture(ref capture);
					ClearPublished();
					lock (_gate)
						_nextStartTimestamp = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * RetryDelaySeconds);
					if (!_failureLogged)
					{
						_failureLogged = true;
						PlatformLog.Log("Audio spectrum: " + exception.Message);
					}
					_wake.WaitOne(100);
					continue;
				}
			}
			_wake.WaitOne(_desiredActive ? 250 : 50);
		}
		StopCapture(ref capture);
	}

	private void StartCapture(out LowLatencyLoopbackCapture? capture)
	{
		capture = null;
		MMDevice device = WasapiLoopbackCapture.GetDefaultLoopbackCaptureDevice();
		LowLatencyLoopbackCapture candidate;
		try
		{
			candidate = new LowLatencyLoopbackCapture(device, CaptureBufferMilliseconds);
		}
		catch
		{
			device.Dispose();
			throw;
		}
		try
		{
			WaveFormat format = candidate.WaveFormat
				?? throw new InvalidOperationException("The output device did not expose a capture format.");
			var processor = new SpectrumAnalyzer(format.SampleRate, format.Channels);
			var decoder = new SampleDecoder(format);
			int generation = Interlocked.Increment(ref _generation);
			int revision = 0;
			candidate.DataAvailable += (_, args) =>
			{
				if (generation != Volatile.Read(ref _generation)) return;
				try
				{
					if (args.BytesRecorded <= 0)
						processor.Reset();
					else
						decoder.Feed(args.Buffer.AsSpan(0, args.BytesRecorded), processor);
					int currentRevision = processor.Revision;
					if (currentRevision == revision) return;
					revision = currentRevision;
					lock (_gate)
					{
						if (_disposed || generation != _generation || !_desiredActive) return;
						processor.CopyBands(_bands);
						_lastPublishTimestamp = Stopwatch.GetTimestamp();
						_hasData = true;
					}
				}
				catch (Exception exception)
				{
					if (Interlocked.Exchange(ref _decodeErrorLogged, 1) == 0)
						PlatformLog.Log("Audio spectrum block: " + exception.Message);
				}
			};
			candidate.RecordingStopped += (_, args) =>
			{
				if (generation != Volatile.Read(ref _generation)) return;
				if (args.Exception != null)
					PlatformLog.Log("Audio spectrum stopped: " + args.Exception.Message);
				lock (_gate)
				{
					if (generation == _generation) _restartRequested = true;
				}
				_wake.Set();
			};
			candidate.StartRecording();
			capture = candidate;
		}
		catch
		{
			Interlocked.Increment(ref _generation);
			try
			{
				candidate.Dispose();
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Audio spectrum release: " + exception.Message);
			}
			throw;
		}
	}

	private void StopCapture(ref LowLatencyLoopbackCapture? capture)
	{
		Interlocked.Increment(ref _generation);
		LowLatencyLoopbackCapture? active = capture;
		capture = null;
		lock (_gate) _restartRequested = false;
		if (active == null) return;
		try
		{
			active.StopRecording();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Audio spectrum stop: " + exception.Message);
		}
		try
		{
			active.Dispose();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Audio spectrum release: " + exception.Message);
		}
	}

	private void ClearPublished()
	{
		lock (_gate)
		{
			Array.Clear(_bands);
			_hasData = false;
		}
	}

	public void Dispose()
	{
		Thread? worker;
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			_desiredActive = false;
			worker = _worker;
		}
		_wake.Set();
		if (worker == null || worker == Thread.CurrentThread || worker.Join(5000))
			_wake.Dispose();
	}

	private sealed class LowLatencyLoopbackCapture : WasapiCapture
	{
		public LowLatencyLoopbackCapture(MMDevice device, int bufferMilliseconds)
			: base(device, useEventSync: false, audioBufferMillisecondsLength: bufferMilliseconds)
		{
		}

		protected override AudioClientStreamFlags GetAudioClientStreamFlags() => AudioClientStreamFlags.Loopback;
	}

	private sealed class SampleDecoder
	{
		private readonly int _bytesPerSample;
		private readonly bool _isFloat;
		private float[] _buffer = Array.Empty<float>();

		public SampleDecoder(WaveFormat format)
		{
			_bytesPerSample = format.BitsPerSample / 8;
			_isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
				|| (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubFormat);
		}

		public void Feed(ReadOnlySpan<byte> bytes, SpectrumAnalyzer analyzer)
		{
			if (_bytesPerSample <= 0) return;
			if (_isFloat && _bytesPerSample == 4)
			{
				analyzer.ProcessInterleaved(MemoryMarshal.Cast<byte, float>(bytes));
				return;
			}
			if (_isFloat && _bytesPerSample != 8) return;
			int sampleCount = bytes.Length / _bytesPerSample;
			if (sampleCount <= 0) return;
			if (_buffer.Length < sampleCount) _buffer = new float[sampleCount];
			if (_isFloat)
			{
				for (int i = 0; i < sampleCount; i++)
					_buffer[i] = (float)BinaryPrimitives.ReadDoubleLittleEndian(bytes.Slice(i * 8, 8));
			}
			else
			{
				for (int i = 0; i < sampleCount; i++)
				{
					int offset = i * _bytesPerSample;
					_buffer[i] = _bytesPerSample switch
					{
						1 => (sbyte)bytes[offset] / 128f,
						2 => BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(offset, 2)) / 32768f,
						3 => (float)(((bytes[offset] << 8) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 24)) >> 8) / 8388608f,
						_ => BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, 4)) / 2147483648f,
					};
				}
			}
			analyzer.ProcessInterleaved(_buffer.AsSpan(0, sampleCount));
		}
	}
}
