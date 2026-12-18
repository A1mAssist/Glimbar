using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace Glimbar.Platform.Graphics;

internal sealed class DesktopDuplicationOutput
{
	public readonly ID3D11Device Device;

	public readonly ID3D11DeviceContext Context;

	public RawRect Bounds;

	private IDXGIOutputDuplication? _duplication;

	private ID3D11Texture2D? _frame;

	private int _references;

	private int _failureCode;

	public long FrameVersion { get; private set; }

	private const int DuplicationLostHResult = -2005270490;

	private const int UnsupportedFormatHResult = -2005270524;

	public DesktopDuplicationOutput(ID3D11Device device, IDXGIOutputDuplication duplication, RawRect bounds)
	{
		Device = device;
		Context = device.ImmediateContext;
		_duplication = duplication;
		Bounds = bounds;
	}

	public ID3D11Texture2D FrameTexture => _frame ?? throw new InvalidOperationException("no frame yet");

	public bool HasFrame()
	{
		return _frame is not null;
	}

	public IDXGIOutputDuplication GetDuplication()
	{
		if (_failureCode != 0 || _duplication is null)
		{
			throw Marshal.GetExceptionForHR((_failureCode != 0) ? _failureCode : (-2005270490)) ?? new InvalidOperationException("duplication lost");
		}
		return _duplication;
	}

	public bool TryAddReference()
	{
		lock (this)
		{
			if (_failureCode != 0 || _duplication is null)
			{
				return false;
			}
			_references++;
			return true;
		}
	}

	public void ReleaseReference()
	{
		bool releaseNative = false;
		lock (this)
		{
			if (_references > 0 && --_references == 0)
			{
				ReleaseDuplicationResources();
				releaseNative = true;
			}
		}
		if (releaseNative)
		{
			Context.Dispose();
			Device.Dispose();
		}
	}

	public bool TryAcquireNextFrame(uint timeoutMs)
	{
		var duplication = GetDuplication();
		try
		{
			Result acquireResult = duplication.AcquireNextFrame(timeoutMs, out var frameInfo, out var desktopResource);
			if (acquireResult.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code)
			{
				return false;
			}
			acquireResult.CheckError();
			try
			{
				if (frameInfo.LastPresentTime == 0L)
				{
					return false;
				}
				using ID3D11Texture2D desktopTexture = desktopResource.QueryInterface<ID3D11Texture2D>();
				if (_frame is null)
				{
					Texture2DDescription description = desktopTexture.Description;
					Format format = description.Format;
					bool supportedFormat = format == Format.B8G8R8A8_UNorm || format - 90 <= Format.R32G32B32A32_Typeless;
					if (!supportedFormat || description.Width != Bounds.Right - Bounds.Left || description.Height != Bounds.Bottom - Bounds.Top)
					{
						throw new COMException($"the screen comes as {description.Format} {description.Width}x{description.Height}, not 8-bit BGRA {Bounds.Right - Bounds.Left}x{Bounds.Bottom - Bounds.Top}", -2005270524);
					}
					_frame = Device.CreateTexture2D(new Texture2DDescription(description.Format, description.Width, description.Height, 1u, 1u));
				}
				Context.CopyResource(_frame, desktopTexture);
				FrameVersion++;
				return true;
			}
			finally
			{
				desktopResource?.Dispose();
				duplication.ReleaseFrame();
			}
		}
		catch (Exception exception)
		{
			InvalidateDuplication(exception);
			throw;
		}
	}

	public void InvalidateDuplication(Exception error)
	{
		if (_failureCode == 0)
		{
			_failureCode = ((error.HResult != 0) ? error.HResult : (-2005270490));
		}
		ReleaseDuplicationResources();
	}

	private void ReleaseDuplicationResources()
	{
		_frame?.Dispose();
		_frame = null;
		_duplication?.Dispose();
		_duplication = null;
	}
}
