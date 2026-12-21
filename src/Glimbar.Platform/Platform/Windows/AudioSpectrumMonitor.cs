using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Media.Lyrics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Glimbar.Platform.Windows;

/// <summary>
/// Captures the playing app through process loopback when available and falls
/// back to the Windows output mix. It publishes six FFT-derived bands.
/// </summary>
internal sealed class AudioSpectrumMonitor : IDisposable
{
	public const int BandCount = SpectrumAnalyzer.BandCount;

	// 20 ms packets keep the analyser responsive without a busy loop.
	private const int CaptureBufferMilliseconds = 20;
	private const double StaleDataSeconds = 1.0;
	private const double RetryDelaySeconds = 1.5;
	private const double ProcessRetryDelaySeconds = 60.0;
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
	private bool _processLoopbackFailed;
	private bool _processFailureLogged;
	private int _decodeErrorLogged;
	private long _lastPublishTimestamp;
	private long _lastRequestTimestamp;
	private long _activeUntilTimestamp;
	private long _nextStartTimestamp;
	private long _processLoopbackRetryAt;
	private int _generation;
	private int[] _targetProcessIds = Array.Empty<int>();
	private string _captureMode = "system";

	public string CaptureMode
	{
		get
		{
			lock (_gate)
				return _captureMode;
		}
	}

	public void SetTargetProcessIds(System.Collections.Generic.IReadOnlyList<int>? processIds)
	{
		int[] next = [];
		if (processIds is { Count: > 0 })
		{
			var unique = new System.Collections.Generic.List<int>(processIds.Count);
			foreach (int processId in processIds)
			{
				if (processId > 0 && !unique.Contains(processId))
					unique.Add(processId);
			}
			next = unique.ToArray();
		}
		lock (_gate)
		{
			if (_disposed || _targetProcessIds.AsSpan().SequenceEqual(next))
				return;
			_targetProcessIds = next;
			_processLoopbackFailed = false;
			_processLoopbackRetryAt = 0;
			_processFailureLogged = false;
			_restartRequested = true;
			_nextStartTimestamp = 0;
		}
		_wake.Set();
	}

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
		int roResult = RoInitialize(1);
		LowLatencyLoopbackCapture? systemCapture = null;
		ProcessCaptureState? processCapture = null;
		try
		{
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
					StopSystemCapture(ref systemCapture);
					StopProcessCapture(ref processCapture);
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
				if (restart)
				{
					StopSystemCapture(ref systemCapture);
					StopProcessCapture(ref processCapture);
				}
				if (systemCapture == null && processCapture == null)
				{
					if (!TryStartProcessCapture(out processCapture))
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
							StartSystemCapture(out systemCapture);
							_failureLogged = false;
							lock (_gate) _captureMode = "system";
						}
						catch (Exception exception)
						{
							StopSystemCapture(ref systemCapture);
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
				}
				if (processCapture is { } activeProcess)
				{
					try
					{
						if (!DrainProcessCapture(activeProcess))
						{
							// The player exited or restarted: drop the dead capture and fall back to the system mix until a new process id arrives.
							StopProcessCapture(ref processCapture);
							lock (_gate)
							{
								_processLoopbackFailed = true;
								_processLoopbackRetryAt = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 1.5);
							}
							continue;
						}
					}
					catch (Exception exception)
					{
						PlatformLog.Log("Audio spectrum process capture: " + exception.Message);
						StopProcessCapture(ref processCapture);
						lock (_gate)
						{
							_processLoopbackFailed = true;
							_processLoopbackRetryAt = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * ProcessRetryDelaySeconds);
						}
						continue;
					}
					_wake.WaitOne(15);
				}
				else
				{
					_wake.WaitOne(_desiredActive ? 250 : 50);
				}
			}
		}
		finally
		{
			StopSystemCapture(ref systemCapture);
			StopProcessCapture(ref processCapture);
			if (roResult >= 0)
				RoUninitialize();
		}
	}

	private bool TryStartProcessCapture(out ProcessCaptureState? state)
	{
		state = null;
		int targetProcessId;
		bool shouldAttempt;
		lock (_gate)
		{
			targetProcessId = AudioLoopbackPolicy.SelectTargetProcess(_targetProcessIds);
			bool supported = AudioLoopbackPolicy.SupportsProcessLoopback(Environment.OSVersion.Version.Build);
			shouldAttempt = AudioLoopbackPolicy.ShouldAttemptProcess(
				targetProcessId > 0, supported, _processLoopbackFailed,
				Stopwatch.GetTimestamp(), _processLoopbackRetryAt);
		}
		if (!shouldAttempt)
			return false;
		ProcessLoopbackAudioCapture? capture = null;
		try
		{
			capture = ProcessLoopbackAudioCapture.Start(targetProcessId);
			WaveFormat format = capture.Format;
			var stateCandidate = new ProcessCaptureState(
				capture,
				new SpectrumAnalyzer(format.SampleRate, format.Channels),
				new SampleDecoder(format),
				Interlocked.Increment(ref _generation),
				targetProcessId);
			state = stateCandidate;
			capture = null;
			lock (_gate)
			{
				_captureMode = "process";
				_processLoopbackFailed = false;
				_processFailureLogged = false;
			}
			return true;
		}
		catch (Exception exception)
		{
			capture?.Dispose();
			lock (_gate)
			{
				_processLoopbackFailed = true;
				_processLoopbackRetryAt = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * ProcessRetryDelaySeconds);
				if (!_processFailureLogged)
				{
					_processFailureLogged = true;
					PlatformLog.Log($"Audio spectrum: process loopback for PID {targetProcessId} unavailable, using system mix: {exception.Message}");
				}
			}
			return false;
		}
	}

	private bool DrainProcessCapture(ProcessCaptureState state)
	{
		for (int packets = 0; packets < 8 && state.Capture.TryRead(out ReadOnlySpan<byte> data, out bool silent); packets++)
		{
			state.LastPacketTimestamp = Stopwatch.GetTimestamp();
			if (silent || data.Length == 0)
				state.Processor.Reset();
			else
				state.Decoder.Feed(data, state.Processor);
			int revision = state.Processor.Revision;
			if (revision == state.Revision)
				continue;
			state.Revision = revision;
			lock (_gate)
			{
				if (_disposed || state.Generation != _generation || !_desiredActive)
					return true;
				state.Processor.CopyBands(_bands);
				_lastPublishTimestamp = Stopwatch.GetTimestamp();
				_hasData = true;
			}
		}
		long now = Stopwatch.GetTimestamp();
		if (now - state.LastPacketTimestamp <= (long)(Stopwatch.Frequency * 2.0))
			return true;
		return IsProcessAlive(state.ProcessId);
	}

	private static bool IsProcessAlive(int processId)
	{
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(processId);
			return !process.HasExited;
		}
		catch (ArgumentException)
		{
			return false;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	private void StartSystemCapture(out LowLatencyLoopbackCapture? capture)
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

	private void StopSystemCapture(ref LowLatencyLoopbackCapture? capture)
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

	private void StopProcessCapture(ref ProcessCaptureState? capture)
	{
		Interlocked.Increment(ref _generation);
		ProcessCaptureState? active = capture;
		capture = null;
		if (active == null)
			return;
		try
		{
			active.Capture.Dispose();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Audio spectrum process release: " + exception.Message);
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

	private sealed class ProcessCaptureState(
		ProcessLoopbackAudioCapture capture,
		SpectrumAnalyzer processor,
		SampleDecoder decoder,
		int generation,
		int processId)
	{
		public ProcessLoopbackAudioCapture Capture { get; } = capture;
		public SpectrumAnalyzer Processor { get; } = processor;
		public SampleDecoder Decoder { get; } = decoder;
		public int Generation { get; } = generation;
		public int ProcessId { get; } = processId;
		public long LastPacketTimestamp { get; set; } = Stopwatch.GetTimestamp();
		public int Revision { get; set; }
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

	[DllImport("combase.dll", EntryPoint = "RoInitialize")]
	private static extern int RoInitialize(int initType);

	[DllImport("combase.dll", EntryPoint = "RoUninitialize")]
	private static extern void RoUninitialize();
}
