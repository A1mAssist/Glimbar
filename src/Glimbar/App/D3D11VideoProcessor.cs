using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace Glimbar.App;

internal sealed class D3D11VideoProcessor : IDisposable
{
	private readonly ID3D11VideoDevice _videoDevice;

	private readonly ID3D11VideoContext _videoContext;

	private readonly ID3D11VideoProcessorEnumerator _enumerator;

	private readonly ID3D11VideoProcessor _processor;

	private readonly bool _limitedRangeInput;

	private readonly bool _nv12Output;

	private readonly bool _useBt709;

	private readonly Dictionary<(nint Texture, uint Slice), ID3D11VideoProcessorInputView> _inputViews = new();

	private readonly Dictionary<nint, ID3D11VideoProcessorOutputView> _outputViews = new();

	private static readonly (ColourControl Control, VideoProcessorFilter Filter, VideoProcessorFilterCaps Cap)[] ColourFilters = new (ColourControl, VideoProcessorFilter, VideoProcessorFilterCaps)[4]
	{
		(ColourControl.Hue, VideoProcessorFilter.Hue, VideoProcessorFilterCaps.Hue),
		(ColourControl.Saturation, VideoProcessorFilter.Saturation, VideoProcessorFilterCaps.Saturation),
		(ColourControl.Brightness, VideoProcessorFilter.Brightness, VideoProcessorFilterCaps.Brightness),
		(ColourControl.Contrast, VideoProcessorFilter.Contrast, VideoProcessorFilterCaps.Contrast)
	};

	public D3D11VideoProcessor(ID3D11Device device, int inputWidth, int inputHeight, int outputWidth, int outputHeight, Rational frameRate, bool limitedRangeInput, bool useBt709, bool nv12Output = false, int rotationDegrees = 0)
	{
		_videoDevice = device.QueryInterface<ID3D11VideoDevice>();
		_videoContext = device.ImmediateContext.QueryInterface<ID3D11VideoContext>();
		VideoProcessorContentDescription description = new VideoProcessorContentDescription
		{
			InputFrameFormat = VideoFrameFormat.Progressive,
			InputFrameRate = frameRate,
			OutputFrameRate = frameRate,
			InputWidth = (uint)inputWidth,
			InputHeight = (uint)inputHeight,
			OutputWidth = (uint)outputWidth,
			OutputHeight = (uint)outputHeight,
			Usage = VideoUsage.PlaybackNormal
		};
		_enumerator = _videoDevice.CreateVideoProcessorEnumerator(description);
		_processor = _videoDevice.CreateVideoProcessor(_enumerator, 0u);
		_videoContext.VideoProcessorSetStreamAutoProcessingMode(_processor, 0u, false);
		_videoContext.VideoProcessorSetStreamFrameFormat(_processor, 0u, VideoFrameFormat.Progressive);
		_limitedRangeInput = limitedRangeInput;
		_nv12Output = nv12Output;
		_useBt709 = useBt709;
		SetDefaultColourSpace();
		if (rotationDegrees != 0)
		{
			ID3D11VideoContext videoContext = _videoContext;
			ID3D11VideoProcessor videoProcessor = _processor;
			RawBool enable = true;
			videoContext.VideoProcessorSetStreamRotation(videoProcessor, 0u, enable, rotationDegrees switch
			{
				90 => VideoProcessorRotation.Rotation90,
				180 => VideoProcessorRotation.Rotation180,
				270 => VideoProcessorRotation.Rotation270,
				_ => VideoProcessorRotation.Identity,
			});
		}
	}

	private void SetDefaultColourSpace()
	{
		_videoContext.VideoProcessorSetStreamColorSpace(_processor, 0u, new VideoProcessorColorSpace
		{
			RGB_Range = 0u,
			YCbCr_Matrix = (_useBt709 ? 1u : 0u),
			Nominal_Range = (_limitedRangeInput ? 1u : 2u)
		});
		_videoContext.VideoProcessorSetOutputColorSpace(_processor, _nv12Output ? new VideoProcessorColorSpace
		{
			RGB_Range = 0u,
			YCbCr_Matrix = (_useBt709 ? 1u : 0u),
			Nominal_Range = 1u
		} : new VideoProcessorColorSpace
		{
			RGB_Range = 0u,
			Nominal_Range = 2u
		});
	}

	public static bool SupportsP010(ID3D11Device device, int width, int height, VideoLight light, bool nv12Output)
	{
		if (width <= 0 || height <= 0)
		{
			return false;
		}
		try
		{
			using ID3D11VideoDevice videoDevice = device.QueryInterface<ID3D11VideoDevice>();
			using ID3D11VideoProcessorEnumerator enumerator = videoDevice.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
			{
				InputFrameFormat = VideoFrameFormat.Progressive,
				InputFrameRate = new Rational(30u, 1u),
				OutputFrameRate = new Rational(30u, 1u),
				InputWidth = (uint)width,
				InputHeight = (uint)height,
				OutputWidth = (uint)width,
				OutputHeight = (uint)height,
				Usage = VideoUsage.PlaybackNormal
			});
			if (!enumerator.CheckVideoProcessorFormat(Format.P010, out var flags).Success || !flags.HasFlag(VideoProcessorFormatSupport.Input))
			{
				return false;
			}
			if (light == VideoLight.Screen)
			{
				return true;
			}
			using ID3D11VideoProcessorEnumerator1? conversionSupport = enumerator.QueryInterfaceOrNull<ID3D11VideoProcessorEnumerator1>();
			using ID3D11VideoContext1? videoContext = device.ImmediateContext.QueryInterfaceOrNull<ID3D11VideoContext1>();
			if (conversionSupport is null || videoContext is null)
			{
				return false;
			}
			var (inputColorSpace, outputColorSpace) = GetColourSpaces(light, nv12Output);
			return conversionSupport.CheckVideoProcessorFormatConversion(Format.P010, inputColorSpace, nv12Output ? Format.NV12 : Format.B8G8R8A8_UNorm, outputColorSpace);
		}
		catch (SharpGenException)
		{
			return false;
		}
	}

	public static IEnumerable<string> DescribeFormatSupport(ID3D11Device device)
	{
		using ID3D11VideoDevice videoDevice = device.QueryInterface<ID3D11VideoDevice>();
		using ID3D11VideoProcessorEnumerator enumerator = videoDevice.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
		{
			InputFrameFormat = VideoFrameFormat.Progressive,
			InputFrameRate = new Rational(30u, 1u),
			OutputFrameRate = new Rational(30u, 1u),
			InputWidth = 3840u,
			InputHeight = 2160u,
			OutputWidth = 1920u,
			OutputHeight = 1080u,
			Usage = VideoUsage.PlaybackNormal
		});
		enumerator.CheckVideoProcessorFormat(Format.P010, out var flags);
		yield return $"P010 as the video processor sees it: {flags}";
		using ID3D11VideoProcessorEnumerator1? conversionSupport = enumerator.QueryInterfaceOrNull<ID3D11VideoProcessorEnumerator1>();
		if (conversionSupport is null)
		{
			yield return "no way to ask about colours";
			yield break;
		}
		ColorSpaceType[] array = new ColorSpaceType[6]
		{
			ColorSpaceType.YcbcrStudioG22LeftP709,
			ColorSpaceType.YcbcrStudioG22LeftP2020,
			ColorSpaceType.YcbcrStudioG22TopLeftP2020,
			ColorSpaceType.YcbcrStudioG2084LeftP2020,
			ColorSpaceType.YcbcrStudioG2084TopLeftP2020,
			ColorSpaceType.YcbcrStudioGhlgTopLeftP2020
		};
		foreach (ColorSpaceType sourceColorSpace in array)
		{
			List<string> list = new List<string>();
			(Format, ColorSpaceType)[] outputFormats = new (Format, ColorSpaceType)[7]
			{
				(Format.NV12, ColorSpaceType.YcbcrStudioG22LeftP709),
				(Format.NV12, ColorSpaceType.YcbcrStudioG22TopLeftP2020),
				(Format.B8G8R8A8_UNorm, ColorSpaceType.RgbFullG22NoneP709),
				(Format.B8G8R8A8_UNorm, ColorSpaceType.RgbStudioG22NoneP709),
				(Format.R10G10B10A2_UNorm, ColorSpaceType.RgbFullG22NoneP709),
				(Format.R10G10B10A2_UNorm, ColorSpaceType.RgbFullG2084NoneP2020),
				(Format.P010, sourceColorSpace)
			};
			for (int index = 0; index < outputFormats.Length; index++)
			{
				var (format, targetColorSpace) = outputFormats[index];
				if ((bool)conversionSupport.CheckVideoProcessorFormatConversion(Format.P010, sourceColorSpace, format, targetColorSpace))
				{
					list.Add($"{format} {targetColorSpace}");
				}
			}
			yield return $"from {sourceColorSpace}: {(list.Count == 0 ? "nothing" : string.Join("; ", list))}";
		}
	}

	private static (ColorSpaceType From, ColorSpaceType To) GetColourSpaces(VideoLight light, bool nv12Output)
	{
		return (From: light switch
		{
			VideoLight.Hdr10 => ColorSpaceType.YcbcrStudioG2084LeftP2020,
			VideoLight.Hlg => ColorSpaceType.YcbcrStudioGhlgTopLeftP2020,
			VideoLight.Wide => ColorSpaceType.YcbcrStudioG22LeftP2020,
			_ => ColorSpaceType.YcbcrStudioG22LeftP709,
		}, To: nv12Output ? ColorSpaceType.YcbcrStudioG22LeftP709 : ColorSpaceType.RgbFullG22NoneP709);
	}

	public void SetVideoLight(VideoLight light)
	{
		if (light == VideoLight.Screen)
		{
			SetDefaultColourSpace();
			return;
		}
		using ID3D11VideoContext1 videoContext = _videoContext.QueryInterface<ID3D11VideoContext1>();
		var (inputColorSpace, outputColorSpace) = GetColourSpaces(light, _nv12Output);
		videoContext.VideoProcessorSetStreamColorSpace1(_processor, 0u, inputColorSpace);
		videoContext.VideoProcessorSetOutputColorSpace1(_processor, outputColorSpace);
	}

	public static bool SupportsRotation(ID3D11Device device, int width, int height, Rational frameRate)
	{
		try
		{
			using ID3D11VideoDevice videoDevice = device.QueryInterface<ID3D11VideoDevice>();
			using ID3D11VideoProcessorEnumerator enumerator = videoDevice.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
			{
				InputFrameFormat = VideoFrameFormat.Progressive,
				InputFrameRate = frameRate,
				OutputFrameRate = frameRate,
				InputWidth = (uint)width,
				InputHeight = (uint)height,
				OutputWidth = (uint)width,
				OutputHeight = (uint)height,
				Usage = VideoUsage.PlaybackNormal
			});
			return (enumerator.VideoProcessorCaps.FeatureCaps & VideoProcessorFeatureCaps.Rotation) != 0;
		}
		catch (SharpGenException)
		{
			return false;
		}
	}

	public void ProcessFrame(ID3D11Texture2D source, uint slice, ID3D11Texture2D destination, RawRect? crop = null)
	{
		if (!_inputViews.TryGetValue((source.NativePointer, slice), out ID3D11VideoProcessorInputView? inputView))
		{
			inputView = _videoDevice.CreateVideoProcessorInputView(source, _enumerator, new VideoProcessorInputViewDescription
			{
				FourCC = 0u,
				ViewDimension = VideoProcessorInputViewDimension.Texture2D,
				Texture2D = new Texture2DVideoProcessorInputView
				{
					MipSlice = 0u,
					ArraySlice = slice
				}
			});
			_inputViews[(source.NativePointer, slice)] = inputView;
		}
		if (!_outputViews.TryGetValue(destination.NativePointer, out ID3D11VideoProcessorOutputView? outputView))
		{
			outputView = _videoDevice.CreateVideoProcessorOutputView(destination, _enumerator, new VideoProcessorOutputViewDescription
			{
				ViewDimension = VideoProcessorOutputViewDimension.Texture2D,
				Texture2D = new Texture2DVideoProcessorOutputView
				{
					MipSlice = 0u
				}
			});
			_outputViews[destination.NativePointer] = outputView;
		}
		_videoContext.VideoProcessorSetStreamSourceRect(_processor, 0u, crop.HasValue, crop);
		_videoContext.VideoProcessorBlt(_processor, outputView, 0u, 1u, new VideoProcessorStream[1]
		{
			new VideoProcessorStream
			{
				Enable = true,
				InputSurface = inputView
			}
		}).CheckError();
	}

	public string? ApplyColour(WallpaperColour colour)
	{
		VideoProcessorFilterCaps filterCaps = _enumerator.VideoProcessorCaps.FilterCaps;
		List<string>? list = null;
		(ColourControl, VideoProcessorFilter, VideoProcessorFilterCaps)[] array = ColourFilters;
		for (int index = 0; index < array.Length; index++)
		{
			var (colourControl, filter, videoProcessorFilterCaps) = array[index];
			if ((filterCaps & videoProcessorFilterCaps) == 0)
			{
				if (colour.GetControlValue(colourControl) != WallpaperColour.Default.GetControlValue(colourControl))
				{
					(list ?? (list = new List<string>())).Add(colourControl.ToString().ToLowerInvariant());
				}
			}
			else
			{
				_enumerator.GetVideoProcessorFilterRange(filter, out var range);
				int filterLevel = WallpaperColour.ConvertSliderValue(colourControl, colour.GetControlValue(colourControl), range.Minimum, range.Maximum, range.Default, range.Multiplier);
				_videoContext.VideoProcessorSetStreamFilter(_processor, 0u, filter, filterLevel != range.Default, filterLevel);
			}
		}
		if (list != null)
		{
			return "this graphics card's video processor has no " + string.Join(" or ", list) + " control";
		}
		return null;
	}

	public string DescribeColourControls()
	{
		VideoProcessorFilterCaps supportedFilters = _enumerator.VideoProcessorCaps.FilterCaps;
		return string.Join(", ", ColourFilters.Select(((ColourControl Control, VideoProcessorFilter Filter, VideoProcessorFilterCaps Cap) filterOption) =>
		{
			if ((supportedFilters & filterOption.Cap) == 0)
			{
				return filterOption.Control.ToString() + " none";
			}
			_enumerator.GetVideoProcessorFilterRange(filterOption.Filter, out var range);
			return $"{filterOption.Control} {range.Minimum}..{range.Maximum} (as made {range.Default}, x{range.Multiplier})";
		}));
	}

	public void ClearInputViews()
	{
		foreach (ID3D11VideoProcessorInputView value in _inputViews.Values)
		{
			value.Dispose();
		}
		_inputViews.Clear();
	}

	public void Dispose()
	{
		ClearInputViews();
		foreach (ID3D11VideoProcessorOutputView value in _outputViews.Values)
		{
			value.Dispose();
		}
		_outputViews.Clear();
		_processor.Dispose();
		_enumerator.Dispose();
		_videoContext.Dispose();
		_videoDevice.Dispose();
	}
}
