using System;
using Glimbar.App;
using Glimbar.Core.Common;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class LiveWallpaperPlayer
{
	internal static bool CanCopyFrame(int width, int height, nint destination, int stride) =>
		destination != 0 && width > 0 && height > 0 && stride >= 4L * width;

	public unsafe bool TryCopyScreenFrame(ScreenRect screen, int width, int height, nint destination, int stride)
	{
		lock (_captureLock)
		{
			if (_disposed || _reader == null || _device is null || !HasPresentedFrame || !CanCopyFrame(width, height, destination, stride))
			{
				return false;
			}
			if (_captureSize != (width, height) || _captureProcessor == null || _captureTexture is null || _captureStaging is null)
			{
				ReleaseCaptureTextures();
				Texture2DDescription description = new Texture2DDescription
				{
					Width = (uint)width,
					Height = (uint)height,
					MipLevels = 1u,
					ArraySize = 1u,
					Format = Format.B8G8R8A8_UNorm,
					SampleDescription = new SampleDescription(1u, 0u),
					Usage = ResourceUsage.Default,
					BindFlags = (BindFlags.ShaderResource | BindFlags.RenderTarget)
				};
				_captureTexture = _device.CreateTexture2D(in description);
				description.Usage = ResourceUsage.Staging;
				description.BindFlags = BindFlags.None;
				description.CPUAccessFlags = CpuAccessFlags.Read;
				_captureStaging = _device.CreateTexture2D(in description);
				_captureProcessor = new D3D11VideoProcessor(_device, _outputSize.Width, _outputSize.Height, width, height, new Rational(30u, 1u), _reader.UsesNv12, _reader.FrameHeight >= 720);
				_captureSize = (Width: width, Height: height);
			}
			VideoPart part = ScreenVideoGeometry.ComputeCroppedPart(_outputSize.Width, _outputSize.Height, screen);
			RawRect crop = new RawRect((int)(part.Left * (double)_outputSize.Width), (int)(part.Top * (double)_outputSize.Height), (int)Math.Ceiling(part.Right * (double)_outputSize.Width), (int)Math.Ceiling(part.Bottom * (double)_outputSize.Height));
			if (!_reader.TextureRingBuffer.TryReadDisplayedFrame(frame => _captureProcessor.ProcessFrame(frame, 0u, _captureTexture, crop)))
			{
				return false;
			}
			ID3D11DeviceContext context = _device.ImmediateContext;
			context.CopyResource(_captureStaging, _captureTexture);
			MappedSubresource mapped = context.Map(_captureStaging, 0u);
			try
			{
				for (int row = 0; row < height; row++)
				{
					Buffer.MemoryCopy((void*)(mapped.DataPointer + (nint)(row * mapped.RowPitch)), (void*)(destination + (nint)row * stride), stride, width * 4);
				}
			}
			finally
			{
				context.Unmap(_captureStaging, 0u);
			}
			return true;
		}
	}

	private void ReleaseCaptureTextures()
	{
		_captureTexture?.Dispose();
		_captureStaging?.Dispose();
		_captureProcessor?.Dispose();
		_captureTexture = null;
		_captureStaging = null;
		_captureProcessor = null;
		_captureSize = default;
	}
}
