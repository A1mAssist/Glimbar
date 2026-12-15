using System;
using System.Diagnostics;
using Glimbar.Core.Common;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace Glimbar.App;

internal sealed class LiveWallpaperDecoder : IDisposable
{
	private const int FirstVideoStream = -4;
	private const int AllStreams = -2;
	private const int ProvidesSamples = 0x100;
	private const int CanProvideSamples = 0x200;
	private readonly IMFSourceReader _reader;
	private readonly IMFTransform _transform;
	private readonly FramePacer _pacer = new();
	private readonly Func<IMFMediaType, bool> _canConvertP010;
	private bool _rewinding;
	private long _rewindStarted;
	private int _submittedFrames;

	public IMFMediaType OutputMediaType { get; private set; }

	public bool IsP010 { get; private set; }

	public bool OutputFormatChanged { get; set; }

	public IMFMediaType InputMediaType { get; }

	public double MaxLoopSeekMilliseconds { get; private set; }

	public long DecodedFrameCount { get; private set; }

	public Action? OnWarmupFrame { get; set; }
	public long LastLoopAdjustmentTicks => _pacer.LastPauseAdjustmentTicks;
	public bool IsWarmingUp { get; private set; } = true;

	public void FinishWarmup() => IsWarmingUp = false;

	private LiveWallpaperDecoder(IMFSourceReader reader, IMFTransform transform, IMFMediaType inputType, IMFMediaType outputType, Func<IMFMediaType, bool> canConvertP010)
	{
		IsP010 = IsTenBitFormat(outputType);
		_reader = reader;
		_transform = transform;
		InputMediaType = inputType;
		OutputMediaType = outputType;
		_canConvertP010 = canConvertP010;
	}

	public static LiveWallpaperDecoder? TryCreate(string path, IMFDXGIDeviceManager deviceManager, Func<IMFMediaType, bool> canConvertP010, out string reason)
	{
		IMFSourceReader? reader = null;
		IMFMediaType? inputType = null;
		IMFTransform? transform = null;
		IMFMediaType? outputType = null;
		try
		{
			reader = MediaFactory.MFCreateSourceReaderFromURL(path, null);
			reader.SetStreamSelection(AllStreams, false);
			reader.SetStreamSelection(FirstVideoStream, true);
			inputType = reader.GetNativeMediaType(FirstVideoStream, 0);
			reader.SetCurrentMediaType(FirstVideoStream, inputType);
			transform = FindHardwareDecoder(inputType.GetGUID(MediaTypeAttributeKeys.Subtype), deviceManager, out reason);
			if (transform is null)
			{
				return null;
			}
			transform.SetInputType(0, inputType, 0);
			outputType = SelectOutputFormat(transform, canConvertP010, inputType);
			if (outputType is null)
			{
				reason = "its decoder does not give NV12, nor 10-bit frames this graphics card can turn into a screen's";
				return null;
			}
			transform.SetOutputType(0, outputType, 0);
			if ((transform.GetOutputStreamInfo(0).Flags & (ProvidesSamples | CanProvideSamples)) == 0)
			{
				reason = "its decoder does not decode on the graphics card here";
				return null;
			}
			transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0u);
			transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0u);
			LiveWallpaperDecoder result = new LiveWallpaperDecoder(reader, transform, inputType, outputType, canConvertP010);
			reader = null;
			transform = null;
			inputType = null;
			outputType = null;
			reason = "";
			return result;
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidCastException or NotSupportedException or UriFormatException)
		{
			reason = exception.GetType().Name + ": " + exception.Message;
			return null;
		}
		finally
		{
			outputType?.Dispose();
			transform?.Dispose();
			inputType?.Dispose();
			reader?.Dispose();
		}
	}

	private static IMFTransform? FindHardwareDecoder(Guid subtype, IMFDXGIDeviceManager deviceManager, out string reason)
	{
		reason = "Windows has no decoder for it that works on the graphics card";
		RegisterTypeInfo value = new RegisterTypeInfo
		{
			GuidMajorType = MediaTypeGuids.Video,
			GuidSubtype = subtype
		};
		using IMFActivateCollection candidates = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoDecoder, 81u, value, null);
		foreach (IMFActivate item in candidates)
		{
			IMFTransform? transform = null;
			try
			{
				transform = item.ActivateObject<IMFTransform>();
				using IMFAttributes attributes = transform.Attributes;
				if (attributes is null || attributes.GetUInt32(TransformAttributeKeys.D3D11Aware) == 0)
				{
					continue;
				}
				transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)deviceManager.NativePointer);
				IMFTransform result = transform;
				transform = null;
				return result;
			}
			catch (Exception exception) when (exception is SharpGenException or InvalidCastException or NotImplementedException)
			{
				reason = "Windows' decoder would not take the graphics card (" + exception.Message + ")";
			}
			finally
			{
				transform?.Dispose();
			}
		}
		return null;
	}

	private static IMFMediaType? SelectOutputFormat(IMFTransform transform, Func<IMFMediaType, bool> canConvertP010, IMFMediaType inputType)
	{
		IMFMediaType? selectedFormat = null;
		int index = 0;
		while (true)
		{
			IMFMediaType outputAvailableType;
			try
			{
				outputAvailableType = transform.GetOutputAvailableType(0, index);
			}
			catch (SharpGenException)
			{
				break;
			}
			if (outputAvailableType.GetGUID(MediaTypeAttributeKeys.Subtype) == VideoFormatGuids.NV12)
			{
				selectedFormat?.Dispose();
				return outputAvailableType;
			}
			if (selectedFormat is null && IsTenBitFormat(outputAvailableType))
			{
				selectedFormat = outputAvailableType;
			}
			else
			{
				outputAvailableType.Dispose();
			}
			index++;
		}
		if (selectedFormat is null) return null;
		try
		{
			if (canConvertP010(inputType)) return selectedFormat;
		}
		catch { selectedFormat.Dispose(); throw; }
		selectedFormat.Dispose();
		return null;
	}

	private static bool IsTenBitFormat(IMFMediaType inputType)
	{
		return inputType.GetGUID(MediaTypeAttributeKeys.Subtype) == VideoFormatGuids.P010;
	}

	public void Seek(double seconds)
	{
		_reader.SetCurrentPosition((long)(seconds * TimeSpan.TicksPerSecond));
	}

	public IMFSample ReadFrame(out long sampleTime)
	{
		while (true)
		{
			OutputDataBuffer outputSamples = new OutputDataBuffer
			{
				StreamID = 0
			};
			Result result = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref outputSamples, out var _);
			outputSamples.Events?.Dispose();
			if (result.Success)
			{
				IMFSample sample = outputSamples.Sample;
				if (sample is not null)
				{
					try { sampleTime = sample.SampleTime; }
					catch { sample.Dispose(); throw; }
					DecodedFrameCount++;
					return sample;
				}
			}
			outputSamples.Sample?.Dispose();
			if (result == ResultCode.TransformStreamChange)
			{
				IMFMediaType? selectedFormat = SelectOutputFormat(_transform, _canConvertP010, InputMediaType);
				if (selectedFormat is null)
				{
					break;
				}
				try
				{
					_transform.SetOutputType(0, selectedFormat, 0);
					IsP010 = IsTenBitFormat(selectedFormat);
				}
				catch { selectedFormat.Dispose(); throw; }
				OutputMediaType.Dispose();
				OutputMediaType = selectedFormat;
				OutputFormatChanged = true;
			}
			else
			{
				if (result != ResultCode.TransformNeedMoreInput)
				{
					result.CheckError();
				}
				SubmitNextSample();
			}
		}
		throw new NotSupportedException("the video's decoder stopped giving NV12");
	}

	private void SubmitNextSample()
	{
		using var sample = _reader.ReadSample(FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out var timestamp);
		if (flags.HasFlag(SourceReaderFlag.EndOfStream))
		{
			_rewinding = true;
			_rewindStarted = Stopwatch.GetTimestamp();
			_pacer.Pause();
			_reader.SetCurrentPosition(0L);
		}
		else if (sample is not null && !flags.HasFlag(SourceReaderFlag.StreamTick))
		{
			if (_rewinding)
			{
				_rewinding = false;
				MaxLoopSeekMilliseconds = Math.Max(MaxLoopSeekMilliseconds, Stopwatch.GetElapsedTime(_rewindStarted).TotalMilliseconds);
				WallpaperFrameProbe.WriteComment($"the file's first frame goes in again after {_submittedFrames} frames handed in: {DecodedFrameCount} frames out so far");
			}
			sample.SampleTime = _pacer.Advance(timestamp, sample.SampleDuration);
			_transform.ProcessInput(0, sample, 0);
			_submittedFrames++;
			if (ProcessMemoryReader.DebugEnabled && _submittedFrames <= 18)
			{
				ProcessMemoryReader.LogWallpaperDecodeMemory($"frame {_submittedFrames} of the file handed to the decoder");
			}
			if (IsWarmingUp)
			{
				OnWarmupFrame?.Invoke();
			}
		}
	}

	public void Dispose()
	{
		try
		{
			_transform.ProcessMessage(TMessageType.MessageNotifyEndStreaming, 0u);
		}
		catch (SharpGenException error)
		{
			AppLogger.Log($"Live wallpaper: decoder could not finish streaming ({error.ResultCode})");
		}
		finally
		{
			OutputMediaType.Dispose();
			InputMediaType.Dispose();
			_transform.Dispose();
			_reader.Dispose();
		}
	}
}
