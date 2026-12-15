using System;
using Glimbar.App;
using Glimbar.Core.Wallpaper;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace Glimbar.Shell.Taskbar;

internal sealed class D3D11VideoFrameConverter : IDisposable
{
	private readonly ID3D11Device _device;

	private readonly ID3D11DeviceContext _context;

	private readonly ID3D11Multithread? _multithread;

	private readonly ID3D11VertexShader _vertexShader;

	private readonly ID3D11PixelShader _pixelShader;

	private readonly ID3D11SamplerState _sampler;

	private readonly ID3D11Buffer _constants;

	private readonly ID3D11Texture2D _bgraTexture;

	private readonly ID3D11RenderTargetView _renderTarget;

	private readonly D3D11VideoProcessor _processor;

	private readonly ID3D11Texture2D _nv12Texture;

	private readonly int _width;

	private readonly int _height;

	private readonly RawRect _crop;

	private readonly float _transferMode;

	private (ID3D11Texture2D Texture, ID3D11ShaderResourceView Luma, ID3D11ShaderResourceView Chroma)? _p010;

	public D3D11VideoFrameConverter(ID3D11Device device, RawRect crop, int width, int height, VideoLight light, Rational frameRate, bool useBt709)
	{
		_device = device;
		_context = device.ImmediateContext;
		_multithread = device.QueryInterfaceOrNull<ID3D11Multithread>();
		_crop = crop;
		_width = width;
		_height = height;
		_transferMode = light switch
		{
			VideoLight.Hdr10 => 0,
			VideoLight.Hlg => 1,
			_ => 2,
		};
		_vertexShader = device.CreateVertexShader(Convert.FromBase64String(VideoShaderBytecode.VertexBase64));
		_pixelShader = device.CreatePixelShader(Convert.FromBase64String(VideoShaderBytecode.PixelBase64));
		_sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
		_constants = device.CreateBuffer(new BufferDescription(32u, BindFlags.ConstantBuffer));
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
		_bgraTexture = device.CreateTexture2D(in description);
		_renderTarget = device.CreateRenderTargetView(_bgraTexture);
		_processor = new D3D11VideoProcessor(device, width, height, width, height, frameRate, false, useBt709, true);
		description = new Texture2DDescription
		{
			Width = (uint)width,
			Height = (uint)height,
			MipLevels = 1u,
			ArraySize = 1u,
			Format = Format.NV12,
			SampleDescription = new SampleDescription(1u, 0u),
			Usage = ResourceUsage.Default,
			BindFlags = BindFlags.RenderTarget
		};
		_nv12Texture = device.CreateTexture2D(in description);
	}

	public static bool IsSupported(ID3D11Device device)
	{
		try
		{
			return device.FeatureLevel >= FeatureLevel.Level_10_0 && device.CheckFormatSupport(Format.P010).HasFlag(FormatSupport.ShaderSample);
		}
		catch (SharpGenException)
		{
			return false;
		}
	}

	public ID3D11Texture2D ConvertFrame(ID3D11Texture2D source, uint arraySlice)
	{
		Texture2DDescription description = source.Description;
		var planes = _p010 ??= CreateP010Resources(description.Width, description.Height);
		_multithread?.Enter();
		try
		{
			_context.CopySubresourceRegion(planes.Texture, 0u, 0u, 0u, 0u, source, arraySlice);
			_context.IASetInputLayout(null);
			_context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
			_context.VSSetShader(_vertexShader);
			_context.VSSetConstantBuffer(0u, _constants);
			_context.PSSetShader(_pixelShader);
			_context.PSSetConstantBuffer(0u, _constants);
			_context.PSSetSampler(0u, _sampler);
			_context.PSSetShaderResource(0u, planes.Luma);
			_context.PSSetShaderResource(1u, planes.Chroma);
			_context.RSSetViewport(0f, 0f, _width, _height);
			_context.OMSetRenderTargets(_renderTarget);
			_context.Draw(3u, 0u);
			_context.OMSetRenderTargets(ReadOnlySpan<ID3D11RenderTargetView>.Empty);
			_context.PSUnsetShaderResources(0u, 2u);
		}
		finally
		{
			_multithread?.Leave();
		}
		_processor.ProcessFrame(_bgraTexture, 0u, _nv12Texture);
		return _nv12Texture;
	}

	private (ID3D11Texture2D Texture, ID3D11ShaderResourceView Luma, ID3D11ShaderResourceView Chroma) CreateP010Resources(uint width, uint height)
	{
		Texture2DDescription description = new Texture2DDescription
		{
			Width = width,
			Height = height,
			MipLevels = 1u,
			ArraySize = 1u,
			Format = Format.P010,
			SampleDescription = new SampleDescription(1u, 0u),
			Usage = ResourceUsage.Default,
			BindFlags = BindFlags.ShaderResource
		};
		ID3D11Texture2D texture = _device.CreateTexture2D(in description);
		ID3D11ShaderResourceView? luma = null;
		ID3D11ShaderResourceView? chroma = null;
		try
		{
			luma = _device.CreateShaderResourceView(texture, new ShaderResourceViewDescription(texture, ShaderResourceViewDimension.Texture2D, Format.R16_UNorm));
			chroma = _device.CreateShaderResourceView(texture, new ShaderResourceViewDescription(texture, ShaderResourceViewDimension.Texture2D, Format.R16G16_UNorm));
			ReadOnlySpan<float> data =
			[
				(float)(_crop.Right - _crop.Left) / width, (float)(_crop.Bottom - _crop.Top) / height,
				(float)_crop.Left / width, (float)_crop.Top / height,
				0.5f / width, 0f, _transferMode, 0f
			];
			_context.UpdateSubresource(data, _constants);
			return (texture, luma, chroma);
		}
		catch
		{
			chroma?.Dispose();
			luma?.Dispose();
			texture.Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		if (_p010 is { } planes)
		{
			planes.Chroma.Dispose();
			planes.Luma.Dispose();
			planes.Texture.Dispose();
		}
		_processor.Dispose();
		_nv12Texture.Dispose();
		_renderTarget.Dispose();
		_bgraTexture.Dispose();
		_constants.Dispose();
		_sampler.Dispose();
		_pixelShader.Dispose();
		_vertexShader.Dispose();
		_multithread?.Dispose();
	}
}
