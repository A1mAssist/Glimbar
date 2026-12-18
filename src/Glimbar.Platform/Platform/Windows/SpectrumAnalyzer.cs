using System;
using NAudio.Dsp;

namespace Glimbar.Platform.Windows;

/// <summary>
/// Turns interleaved output samples into the six bands used by the compact
/// waveform. The pipeline follows MediaControls' MRUAudioAnalyzer and
/// MRUWaveformData: Hann-windowed FFT, magnitude sum per band, power gain,
/// frequency tilt and a quartic adjustment curve. Apple's private stops and
/// coefficients live in firmware data, so the constants below are calibrated
/// for ordinary music playback instead of copied from Apple. Each frame is
/// peak-normalized across the six bands so content drives the shape without
/// output volume shrinking the whole indicator.
/// </summary>
internal sealed class SpectrumAnalyzer
{
	public const int BandCount = 6;

	// At 48 kHz these are FFT bins 1, 3, 6, 16, 41, 102 and 256: roughly
	// 47 Hz through 12 kHz, six log-spaced bands with equal musical weight.
	private static readonly float[] StopFrequenciesHz =
	{
		46.875f, 140.625f, 281.25f, 750f, 1921.875f, 4781.25f, 12000f
	};

	private static readonly float[] AdjustmentCoefficients = { 0.9f, 0.55f, -0.22f, 0.08f, -0.01f };
	private const float AmplitudeGain = 0.9f;
	private const float ExponentialGain = 0.62f;
	private const float FrequencyExponent = 0.1f;
	private const float NormalizedBandPeak = 0.75f;
	private const float MinimumSignalPeak = 1e-4f;
	private const int AnalysisRateHz = 30;

	private readonly int _channels;
	private readonly int _fftSize;
	private readonly int _log2FftSize;
	private readonly int _binCount;
	private readonly int _hopSize;
	private readonly float[] _window;
	private readonly float[] _ring;
	private readonly Complex[] _fft;
	private readonly float[] _magnitudes;
	private readonly (int Low, int High)[] _bandBins = new (int, int)[BandCount];
	private readonly float[] _bands = new float[BandCount];
	private int _writePosition;
	private int _framesSinceAnalysis;
	private int _revision;

	public SpectrumAnalyzer(int sampleRate, int channels)
	{
		if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
		if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
		_channels = channels;
		// About a 21 ms window: 1024 at 44.1/48 kHz, 2048 at 96 kHz.
		int fftSize = 256;
		while (fftSize < 4096 && fftSize * 2 <= sampleRate * 0.024f)
			fftSize *= 2;
		_fftSize = fftSize;
		for (int n = fftSize; n > 1; n >>= 1) _log2FftSize++;
		_binCount = fftSize / 2;
		_hopSize = Math.Max(1, (int)MathF.Round(sampleRate / (float)AnalysisRateHz));
		_window = new float[fftSize];
		for (int i = 0; i < fftSize; i++)
			_window[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / fftSize);
		_ring = new float[fftSize];
		_fft = new Complex[fftSize];
		_magnitudes = new float[_binCount];
		double binWidth = sampleRate / (double)fftSize;
		for (int band = 0; band < BandCount; band++)
		{
			int low = (int)Math.Ceiling(StopFrequenciesHz[band] / binWidth);
			int high = (int)Math.Ceiling(StopFrequenciesHz[band + 1] / binWidth);
			low = Math.Clamp(low, 1, _binCount - 1);
			high = Math.Clamp(high, low + 1, _binCount);
			_bandBins[band] = (low, high);
		}
	}

	public int Revision => _revision;

	public void Reset()
	{
		Array.Clear(_ring);
		Array.Clear(_bands);
		_writePosition = 0;
		_framesSinceAnalysis = 0;
		_revision++;
	}

	public void ProcessInterleaved(ReadOnlySpan<float> samples)
	{
		int frames = samples.Length / _channels;
		if (frames <= 0) return;
		if (_channels == 1)
		{
			for (int i = 0; i < frames; i++) Push(samples[i]);
			return;
		}
		float scale = 1f / _channels;
		for (int frame = 0, index = 0; frame < frames; frame++)
		{
			float sum = 0f;
			for (int channel = 0; channel < _channels; channel++)
				sum += samples[index++];
			Push(sum * scale);
		}
	}

	public void CopyBands(Span<float> destination)
	{
		int count = Math.Min(destination.Length, BandCount);
		_bands.AsSpan(0, count).CopyTo(destination);
		for (int i = count; i < destination.Length; i++) destination[i] = 0f;
	}

	private void Push(float sample)
	{
		_ring[_writePosition] = sample;
		if (++_writePosition == _fftSize) _writePosition = 0;
		if (++_framesSinceAnalysis < _hopSize) return;
		_framesSinceAnalysis = 0;
		Analyze();
	}

	private void Analyze()
	{
		int read = _writePosition;
		for (int i = 0; i < _fftSize; i++)
		{
			_fft[i].X = _ring[read] * _window[i];
			_fft[i].Y = 0f;
			if (++read == _fftSize) read = 0;
		}
		FastFourierTransform.FFT(true, _log2FftSize, _fft);
		// NAudio's FFT already divides by N; a Hann-windowed sine peaks at A/4.
		float scale = 4f;
		for (int bin = 0; bin < _binCount; bin++)
		{
			float real = _fft[bin].X;
			float imaginary = _fft[bin].Y;
			_magnitudes[bin] = MathF.Sqrt(real * real + imaginary * imaginary) * scale;
		}
		Span<float> sums = stackalloc float[BandCount];
		float peak = 0f;
		for (int band = 0; band < BandCount; band++)
		{
			(int low, int high) = _bandBins[band];
			float sum = 0f;
			for (int bin = low; bin < high; bin++) sum += _magnitudes[bin];
			sums[band] = sum;
			peak = MathF.Max(peak, sum);
		}
		if (peak < MinimumSignalPeak)
		{
			Array.Clear(_bands);
			_revision++;
			return;
		}
		float normalization = NormalizedBandPeak / peak;
		for (int band = 0; band < BandCount; band++)
		{
			float powered = MathF.Pow(MathF.Max(sums[band] * normalization * AmplitudeGain, 0f), ExponentialGain);
			float tilted = (1f + band * FrequencyExponent) * powered;
			float adjustment = AdjustmentCoefficients[0]
				+ tilted * (AdjustmentCoefficients[1]
					+ tilted * (AdjustmentCoefficients[2]
						+ tilted * (AdjustmentCoefficients[3]
							+ tilted * AdjustmentCoefficients[4])));
			_bands[band] = Math.Clamp(powered * adjustment, 0f, 1f);
		}
		_revision++;
	}
}
