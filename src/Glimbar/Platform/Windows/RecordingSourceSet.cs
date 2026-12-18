using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Platform.Windows;

internal sealed class RecordingSourceSet : IDisposable
{
	public sealed record RecordingSource
	{
		public string Name { get; set; }

		public WasapiCapture Capture { get; set; }

		public WaveFormat Format { get; set; }

		public AudioResampler Resampler { get; set; }

		public TimestampStabilizer Clock { get; set; }

		public float[] DecodeBuffer = Array.Empty<float>();

		public float[] ResampleBuffer = Array.Empty<float>();

		public RecordingSource(string name, WasapiCapture capture, WaveFormat format, AudioResampler resampler, TimestampStabilizer clock)
		{
			this.Name = name;
			this.Capture = capture;
			this.Format = format;
			this.Resampler = resampler;
			this.Clock = clock;
		}

		public void StopAndReleaseCapture()
		{
			try
			{
				Capture.StopRecording();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: " + Name + " stop: " + exception.Message);
			}
			try
			{
				Capture.Dispose();
			}
			catch (Exception releaseError)
			{
				AppLogger.Log("Screen recording: " + Name + " release: " + releaseError.Message);
			}
		}

		public void Deconstruct(
			out string name,
			out WasapiCapture capture,
			out WaveFormat format,
			out AudioResampler resampler,
			out TimestampStabilizer clock)
		{
			name = Name;
			capture = Capture;
			format = Format;
			resampler = Resampler;
			clock = Clock;
		}
	}

	public const int SampleRateHz = 48000;

	public const int ChannelCount = 2;

	private const int FramesPerSample = 960;

	public static readonly TimeSpan SampleDuration = TimeSpan.FromMilliseconds(20L);

	private static readonly TimeSpan CaptureLatency = TimeSpan.FromMilliseconds(200L);

	private const long TimestampToleranceFrames = 3840L;

	private const int ReadWaitSliceMilliseconds = 10;

	private readonly object _gate = new object();

	private readonly AudioRingBuffer _buffer = new AudioRingBuffer(ChannelCount, SampleRateHz * 10);

	private readonly List<RecordingSource> _sources = new List<RecordingSource>();

	private TimeSpan _startTime;

	private long _nextFrame = -1L;

	private static bool _reportedMissingMic;

	private static bool _reportedMissingPcAudio;

	public bool HasActiveSources()
	{
		return _sources.Count > 0;
	}

	public long LimitedSampleCount => _buffer.LimitedSamples;

	public static TimeSpan GetMonotonicTime()
	{
		return TimeSpan.FromTicks((long)((double)Stopwatch.GetTimestamp() * (10000000.0 / (double)Stopwatch.Frequency)));
	}

	public List<string> StartSources(bool recordPcSound, bool recordMicrophone)
	{
		List<string> warnings = new List<string>();
		_startTime = GetMonotonicTime();
		bool pcSoundActive = recordPcSound && TryStartCapture("PC sound", () => new WasapiLoopbackCapture());
		if (recordPcSound && !pcSoundActive && !_reportedMissingPcAudio)
		{
			warnings.Add(GlimbarLocalization.Translate("Glimbar could not record the PC's sound, so this recording leaves it out."));
		}
		_reportedMissingPcAudio = recordPcSound && !pcSoundActive;
		if (recordMicrophone)
		{
			StartMicrophone(pcSoundActive, warnings);
		}
		return warnings;
	}

	private void StartMicrophone(bool pcSoundActive, List<string> warnings)
	{
		if (!HasMicrophone())
		{
			if (!_reportedMissingMic)
			{
				warnings.Add(pcSoundActive ? GlimbarLocalization.Translate("No microphone found, so this recording has only the PC's sound.") : GlimbarLocalization.Translate("No microphone found, so this recording has no sound."));
			}
			_reportedMissingMic = true;
		}
		else
		{
			_reportedMissingMic = false;
			if (!TryStartCapture("microphone", () => new WasapiCapture
			{
				ShareMode = AudioClientShareMode.Shared
			}))
			{
				warnings.Add(pcSoundActive ? GlimbarLocalization.Translate("Windows did not let Glimbar use the microphone, so this recording has only the PC's sound. Allow it in Settings > Privacy > Microphone.") : GlimbarLocalization.Translate("Windows did not let Glimbar use the microphone, so this recording has no sound. Allow it in Settings > Privacy > Microphone."));
			}
		}
	}

	private static bool HasMicrophone()
	{
		using MMDeviceEnumerator devices = new MMDeviceEnumerator();
		return devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
	}

	private bool TryStartCapture(string sourceName, Func<WasapiCapture> createCapture)
	{
		RecordingSource? source = null;
		try
		{
			WasapiCapture wasapiCapture = createCapture();
			WaveFormat waveFormat = wasapiCapture.WaveFormat;
			source = new RecordingSource(sourceName, wasapiCapture, waveFormat, new AudioResampler(waveFormat.SampleRate, waveFormat.Channels, SampleRateHz), new TimestampStabilizer(TimestampToleranceFrames));
			_sources.Add(source);
			wasapiCapture.DataAvailable += (object? _, WaveInEventArgs e) =>
			{
				OnDataAvailable(source, e);
			};
			wasapiCapture.RecordingStopped += (object? _, StoppedEventArgs e) =>
			{
				Exception exception = e.Exception;
				if (exception != null)
				{
					AppLogger.Log("Screen recording: " + sourceName + " stopped: " + exception.Message);
				}
			};
			wasapiCapture.StartRecording();
			AppLogger.Log($"Screen recording: {sourceName} {waveFormat.SampleRate} Hz, {waveFormat.Channels} ch, {waveFormat.Encoding}");
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: " + sourceName + " unavailable: " + exception.Message);
			if (source is not null)
			{
				_sources.Remove(source);
				source.StopAndReleaseCapture();
			}
			return false;
		}
	}

	private void OnDataAvailable(RecordingSource source, WaveInEventArgs e)
	{
		try
		{
			int decodedSamples = DecodeSamples(source.Format, e.Buffer, e.BytesRecorded, ref source.DecodeBuffer);
			int sourceFrames = decodedSamples / source.Format.Channels;
			if (sourceFrames <= 0)
			{
				return;
			}
			int capacity = source.Resampler.OutputSampleCapacity(decodedSamples);
			if (source.ResampleBuffer.Length < capacity)
			{
				source.ResampleBuffer = new float[capacity];
			}
			int resampledSamples = source.Resampler.Process(source.DecodeBuffer.AsSpan(0, decodedSamples), source.ResampleBuffer);
			int outputFrames = resampledSamples / 2;
			if (outputFrames <= 0)
			{
				return;
			}
			TimeSpan blockStart = GetMonotonicTime() - TimeSpan.FromTicks((long)sourceFrames * 10000000L / source.Format.SampleRate) - _startTime;
			long firstFrame = source.Clock.Stabilize((long)Math.Round(blockStart.TotalSeconds * SampleRateHz), outputFrames);
			lock (_gate)
			{
				_buffer.Write(firstFrame, source.ResampleBuffer.AsSpan(0, resampledSamples));
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: " + source.Name + " block: " + exception.Message);
		}
	}

	private static int DecodeSamples(WaveFormat format, byte[] buffer, int bytesRecorded, ref float[] destination)
	{
		int bytesPerSample = format.BitsPerSample / 8;
		if (bytesPerSample <= 0)
		{
			return 0;
		}
		bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat || (format is WaveFormatExtensible waveFormatExtensible && waveFormatExtensible.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
		int sampleCount = bytesRecorded / bytesPerSample;
		if (sampleCount <= 0)
		{
			return 0;
		}
		if (destination.Length < sampleCount)
		{
			destination = new float[sampleCount];
		}
		if (isFloat && bytesPerSample == 4)
		{
			MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, sampleCount * 4)).CopyTo(destination.AsSpan(0, sampleCount));
			return sampleCount;
		}
		if (isFloat && bytesPerSample == 8)
		{
			ReadOnlySpan<double> doubles = MemoryMarshal.Cast<byte, double>(buffer.AsSpan(0, sampleCount * 8));
			for (int index = 0; index < sampleCount; index++)
			{
				destination[index] = (float)doubles[index];
			}
			return sampleCount;
		}
		for (int index = 0; index < sampleCount; index++)
		{
			int offset = index * bytesPerSample;
			destination[index] = (isFloat ? BitConverter.ToSingle(buffer, offset) : (bytesPerSample switch
			{
				3 => (float)(((buffer[offset] << 8) | (buffer[offset + 1] << 16) | (buffer[offset + 2] << 24)) >> 8) / 8388608f,
				2 => (float)BitConverter.ToInt16(buffer, offset) / 32768f,
				_ => (float)BitConverter.ToInt32(buffer, offset) / 2.1474836E+09f,
			}));
		}
		return sampleCount;
	}

	public (TimeSpan At, byte[] Pcm)? ReadNextPcmSample(TimeSpan recordingStart, Func<TimeSpan?> getStopTime)
	{
		if (_nextFrame < 0)
		{
			_nextFrame = Math.Max(0L, ToFrameIndex(recordingStart));
		}
		TimeSpan timestamp = ToTimestamp(_nextFrame);
		while (true)
		{
			if (getStopTime() is { } stopAt && timestamp >= stopAt)
			{
				return null;
			}
			TimeSpan waitTime = timestamp + SampleDuration + CaptureLatency - GetMonotonicTime();
			if (waitTime <= TimeSpan.Zero)
			{
				break;
			}
			Thread.Sleep((waitTime < TimeSpan.FromMilliseconds(ReadWaitSliceMilliseconds)) ? waitTime : TimeSpan.FromMilliseconds(ReadWaitSliceMilliseconds));
		}
		Span<float> samples = stackalloc float[FramesPerSample * ChannelCount];
		lock (_gate)
		{
			_buffer.Read(_nextFrame, samples);
		}
		_nextFrame += FramesPerSample;
		return (timestamp, EncodePcm16(samples));
	}

	private long ToFrameIndex(TimeSpan timestamp)
	{
		return (long)Math.Round((timestamp - _startTime).TotalSeconds * SampleRateHz);
	}

	private TimeSpan ToTimestamp(long frameIndex)
	{
		return _startTime + TimeSpan.FromTicks(frameIndex * TimeSpan.TicksPerSecond / SampleRateHz);
	}

	private static byte[] EncodePcm16(ReadOnlySpan<float> samples)
	{
		byte[] pcm = new byte[samples.Length * 2];
		for (int index = 0; index < samples.Length; index++)
		{
			short sample = (short)Math.Clamp((int)Math.Round(samples[index] * 32767f), -32768, 32767);
			pcm[index * 2] = (byte)sample;
			pcm[index * 2 + 1] = (byte)(sample >> 8);
		}
		return pcm;
	}

	public void Dispose()
	{
		RecordingSource[] sources = _sources.ToArray();
		_sources.Clear();
		foreach (RecordingSource item in sources)
		{
			item.StopAndReleaseCapture();
		}
	}
}
