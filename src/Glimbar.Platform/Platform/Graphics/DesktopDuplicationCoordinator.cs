using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace Glimbar.Platform.Graphics;

internal sealed class DesktopDuplicationCoordinator : IDisposable
{
	private readonly DesktopDuplicationOutput _output;

	private ID3D11Texture2D? _staging;

	private (int W, int H) _stagingSize;

	private ID3D11Texture2D? _luminanceTexture;

	private (int W, int H) _luminanceSize;

	private ulong _lastFingerprint;

	private (int, int) _lastOrigin;

	private long _frameVersion = -1L;
	private bool _forceRead;

	private (int X, int Y, int W, int H) _lastRegion;

	private float _luminance;

	private bool _luminanceDirty = true;

	private long _nextLuminanceCheck;

	private bool _disposed;

	private static readonly Dictionary<string, DesktopDuplicationOutput> _sharedOutputs = new Dictionary<string, DesktopDuplicationOutput>(StringComparer.OrdinalIgnoreCase);

	private static readonly object _outputsLock = new object();

	private static readonly object _creationGate = new object();

	private static readonly object _crashHistoryLock = new object();

	private static readonly HashSet<string> _unavailableOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly HashSet<string> _loggedAdapterMessages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static volatile bool _duplicationDisabledForRun;

	private static readonly string _crashMarkerPath = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "duplication-crashed");

	private static readonly string _crashCountPath = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "duplication-strikes");

	internal const int CrashLimitPerVersion = 2;

	private static bool _crashHistoryLoaded;

	public const int FailureLimitPerOutput = 3;

	private const int AccessDeniedHResult = -2147024891;

	private const int DuplicationLostHResult = -2005270490;

	private const int InvalidArgumentHResult = -2147024809;

	private const int NoInterfaceHResult = -2147467262;

	private const int UnsupportedHResult = -2005270524;

	private static bool _rotationWarningLogged;

	public double LastCaptureSeconds { get; private set; }

	private const uint FrameAcquisitionTimeoutMs = 120u;

	private const double LuminanceCheckIntervalSeconds = 0.25;

	private const float LuminanceChangeThreshold = 0.004f;

	private DesktopDuplicationCoordinator(DesktopDuplicationOutput output)
	{
		_output = output;
	}

	public static bool IsDuplicationDisabledForOutput(string outputName)
	{
		LoadCrashHistoryOnce();
		lock (_outputsLock)
		{
			return _duplicationDisabledForRun || _unavailableOutputs.Contains(outputName);
		}
	}

	private static void LoadCrashHistoryOnce()
	{
		lock (_crashHistoryLock)
		{
			if (_crashHistoryLoaded)
			{
				return;
			}
			_crashHistoryLoaded = true;
			string appVersion = typeof(ScreenCaptureService).Assembly.GetName().Version?.ToString() ?? "";
			int crashCount = 0;
			try
			{
				crashCount = CountedLabelCodec.ParseCount(File.Exists(_crashCountPath) ? File.ReadAllText(_crashCountPath) : null, appVersion);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Glass backdrop: strikes not read: " + exception.Message);
			}
			bool hasCrashMarker = File.Exists(_crashMarkerPath);
			if (hasCrashMarker)
			{
				crashCount++;
				try
				{
					File.WriteAllText(_crashCountPath, CountedLabelCodec.FormatCountedLabel(crashCount, appVersion));
					File.Delete(_crashMarkerPath);
				}
				catch (Exception markerError)
				{
					PlatformLog.Log("Glass backdrop: marker not cleared: " + markerError.Message);
				}
			}
			if (hasCrashMarker || crashCount >= 2)
			{
				_duplicationDisabledForRun = true;
				string fallbackMessage;
				if (crashCount < 2)
				{
					fallbackMessage = "Glass backdrop: an earlier run died asking for desktop duplication; copying the screen this run, asking again next run";
				}
				else
				{
					fallbackMessage = $"Glass backdrop: {crashCount} runs of this version died asking for desktop duplication; copying the screen until an update";
				}
				PlatformLog.Log(fallbackMessage);
			}
		}
	}

	public static bool IsTransientDuplicationError(int hresult)
	{
		if (hresult == -2147024891 || hresult == -2005270490)
		{
			return true;
		}
		return false;
	}

	public static void ResetUnavailableOutputs()
	{
		lock (_outputsLock)
		{
			if (_unavailableOutputs.Count > 0)
			{
				PlatformLog.Log("Glass backdrop: the screens changed; asking again for desktop duplication of " + string.Join(", ", _unavailableOutputs));
			}
			_unavailableOutputs.Clear();
		}
	}

	public static void MarkOutputUnavailable(string outputName, int hresult)
	{
		lock (_outputsLock)
		{
			if (_unavailableOutputs.Add(outputName))
			{
				PlatformLog.Log($"Glass backdrop: duplicating {outputName} kept failing (0x{hresult:X8}); copying that screen instead");
			}
		}
	}

	public static DesktopDuplicationCoordinator? AcquireForMonitor(int screenX, int screenY, string outputName)
	{
		LoadCrashHistoryOnce();
		lock (_outputsLock)
		{
			if (_duplicationDisabledForRun || _unavailableOutputs.Contains(outputName))
			{
				throw new InvalidOperationException("desktop duplication of " + outputName + " refused earlier in this run");
			}
			if (_sharedOutputs.TryGetValue(outputName, out DesktopDuplicationOutput? sharedOutput) && sharedOutput.TryAddReference())
			{
				return new DesktopDuplicationCoordinator(sharedOutput);
			}
		}
		lock (_creationGate)
		{
			lock (_outputsLock)
			{
				if (_duplicationDisabledForRun || _unavailableOutputs.Contains(outputName))
				{
					throw new InvalidOperationException("desktop duplication of " + outputName + " refused earlier in this run");
				}
				if (_sharedOutputs.TryGetValue(outputName, out DesktopDuplicationOutput? existingOutput) && existingOutput.TryAddReference())
				{
					return new DesktopDuplicationCoordinator(existingOutput);
				}
			}
			try
			{
				Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
				File.WriteAllText(_crashMarkerPath, "asking");
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Glass backdrop: marker not written: " + exception.Message);
			}
			try
			{
				DesktopDuplicationOutput? newOutput = CreateOutputAtPoint(screenX, screenY);
				if (newOutput == null)
				{
					return null;
				}
				lock (_outputsLock)
				{
					newOutput.TryAddReference();
					_sharedOutputs[outputName] = newOutput;
				}
				return new DesktopDuplicationCoordinator(newOutput);
			}
			catch (Exception creationError)
			{
				if (IsUnsupportedDuplicationError(creationError.HResult))
				{
					lock (_outputsLock)
					{
						_unavailableOutputs.Add(outputName);
					}
				}
				throw;
			}
			finally
			{
				try
				{
					File.Delete(_crashMarkerPath);
				}
				catch (Exception cleanupError)
				{
					PlatformLog.Log("Glass backdrop: marker not removed: " + cleanupError.Message);
				}
			}
		}
	}

	private static bool ShouldLogAdapterMessage(string message)
	{
		return _loggedAdapterMessages.Add(message);
	}

	internal static bool IsUnsupportedDuplicationError(int hresult)
	{
		if (hresult == -2147467262 || hresult == -2147024809 || hresult == -2005270524)
		{
			return true;
		}
		return false;
	}

	private static DesktopDuplicationOutput? CreateOutputAtPoint(int screenX, int screenY)
	{
		using IDXGIFactory6 factory = DXGI.CreateDXGIFactory1<IDXGIFactory6>();
		Exception? lastError = null;
		IDXGIAdapter1? adapter;
		for (uint adapterIndex = 0u; factory.EnumAdapterByGpuPreference<IDXGIAdapter1>(adapterIndex, GpuPreference.MinimumPower, out adapter).Success; adapterIndex++)
		{
			if (adapter is null) continue;
			using (adapter)
			{
				IDXGIOutput output;
				for (uint outputIndex = 0u; adapter.EnumOutputs(outputIndex, out output).Success; outputIndex++)
				{
					using (output)
					{
						RawRect desktopCoordinates = output.Description.DesktopCoordinates;
						if (screenX < desktopCoordinates.Left || screenX >= desktopCoordinates.Right || screenY < desktopCoordinates.Top || screenY >= desktopCoordinates.Bottom)
						{
							continue;
						}
						ModeRotation rotation = output.Description.Rotation;
						if ((uint)rotation > 1u)
						{
							if (!_rotationWarningLogged)
							{
								_rotationWarningLogged = true;
								PlatformLog.Log("Glass backdrop: " + output.Description.DeviceName + " is rotated; copying the screen instead");
							}
							return null;
						}
						ID3D11Device? device = null;
						IDXGIOutputDuplication? duplication = null;
						try
						{
							D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, new FeatureLevel[2]
							{
								FeatureLevel.Level_11_1,
								FeatureLevel.Level_11_0
							}, out device).CheckError();
							if (device is null) throw new InvalidOperationException("No Direct3D 11 device.");
							using IDXGIOutput5 duplicationOutput = output.QueryInterface<IDXGIOutput5>();
							duplication = CreateBgraOutputDuplication(duplicationOutput, device);
							if (ShouldLogAdapterMessage("duplicating " + output.Description.DeviceName + " on " + adapter.Description1.Description))
							{
								PlatformLog.Log("Glass backdrop: duplicating " + output.Description.DeviceName + " on " + adapter.Description1.Description);
							}
							return new DesktopDuplicationOutput(device, duplication, desktopCoordinates);
						}
						catch (Exception error)
						{
							duplication?.Dispose();
							device?.Dispose();
							lastError = error;
							if (ShouldLogAdapterMessage("failed " + output.Description.DeviceName + " " + adapter.Description1.Description))
							{
								PlatformLog.Log($"Glass backdrop: {output.Description.DeviceName} on {adapter.Description1.Description} at ({desktopCoordinates.Left},{desktopCoordinates.Top})-({desktopCoordinates.Right},{desktopCoordinates.Bottom}): {error.GetType().Name} 0x{error.HResult:X8}");
							}
						}
					}
				}
			}
		}
		if (lastError != null)
		{
			throw lastError;
		}
		return null;
	}

	private unsafe static IDXGIOutputDuplication CreateBgraOutputDuplication(IDXGIOutput5 output, ID3D11Device device)
	{
		delegate* unmanaged[Stdcall]<nint, nint, uint, uint, Format*, nint*, int> duplicateOutput = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, Format*, nint*, int>)(*(IntPtr*)((nint)(*(IntPtr*)output.NativePointer) + (nint)26 * (nint)sizeof(nint)));
		Format format = Format.B8G8R8A8_UNorm;
		nint duplicationPointer = 0;
		Marshal.ThrowExceptionForHR(duplicateOutput(output.NativePointer, device.NativePointer, 0u, 1u, &format, &duplicationPointer));
		return new IDXGIOutputDuplication(duplicationPointer);
	}

	public void ResetFrameFingerprint()
	{
		_lastFingerprint = 0uL;
		_forceRead = true;
	}

	public bool ContainsPoint(int screenX, int screenY)
	{
		RawRect bounds = _output.Bounds;
		if (screenX >= bounds.Left && screenX < bounds.Right && screenY >= bounds.Top)
		{
			return screenY < bounds.Bottom;
		}
		return false;
	}

	public GlassBackdrop? CaptureGlassBackdrop((int X, int Y, int W, int H) region, (int X, int Y, int W, int H) whole, float blurSigma, float scale)
	{
		LastCaptureSeconds = 0.0;
		lock (_output)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			_output.GetDuplication();
			bool hasFrame = _output.HasFrame();
			bool needsCopy = hasFrame && (region != _lastRegion || (region != whole && _luminanceDirty && ScreenCaptureService.GetTimestamp() >= _nextLuminanceCheck));
			bool newFrame = hasFrame && _frameVersion != _output.FrameVersion;
			if (_forceRead && hasFrame)
			{
				// On resume prefer a pending fresh frame, but don't wait for a static desktop to change.
				newFrame = _output.TryAcquireNextFrame(0u) || newFrame;
			}
			else if (!needsCopy && !newFrame)
			{
				newFrame = _output.TryAcquireNextFrame(120u);
				if (!newFrame) return null;
			}
			_forceRead = false;
			if (newFrame) _luminanceDirty = true;
			_frameVersion = _output.FrameVersion;
			_lastRegion = region;
			long captureStartTicks = ScreenCaptureService.GetTimestamp();
			try
			{
				return ReadBackdrop(region, whole, blurSigma, scale);
			}
			catch (Exception exception)
			{
				_output.InvalidateDuplication(exception);
				throw;
			}
			finally
			{
				LastCaptureSeconds = (double)(ScreenCaptureService.GetTimestamp() - captureStartTicks) / (double)Stopwatch.Frequency;
			}
		}
	}

	private ID3D11Texture2D? CopyToStaging((int X, int Y, int W, int H) region, ref ID3D11Texture2D? staging,
		ref (int W, int H) size, out int left, out int top)
	{
		RawRect screen = _output.Bounds;
		left = Math.Max(region.X, screen.Left);
		top = Math.Max(region.Y, screen.Top);
		int right = Math.Min(region.X + region.W, screen.Right);
		int bottom = Math.Min(region.Y + region.H, screen.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width < 2 || height < 2) return null;

		if (staging is null || size != (width, height))
		{
			var previous = staging;
			staging = _output.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,
				(uint)width, (uint)height, 1u, 1u, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
			size = (width, height);
			previous?.Dispose();
		}
		var box = new Box(left - screen.Left, top - screen.Top, 0, right - screen.Left, bottom - screen.Top, 1);
		_output.Context.CopySubresourceRegion(staging, 0u, 0u, 0u, 0u, _output.FrameTexture, 0u, box);
		return staging;
	}

	private void UpdateLuminance((int X, int Y, int W, int H) whole)
	{
		_luminanceDirty = false;
		_nextLuminanceCheck = ScreenCaptureService.GetTimestamp() + ScreenCaptureService.SecondsToStopwatchTicks(LuminanceCheckIntervalSeconds);
		ID3D11Texture2D? texture = CopyToStaging(whole, ref _luminanceTexture, ref _luminanceSize, out var _, out var _);
		if (texture is null)
		{
			return;
		}
		MappedSubresource mapped = _output.Context.Map(texture, 0u);
		try
		{
			_luminance = new BgraFrame(mapped.DataPointer, (int)mapped.RowPitch, _luminanceSize.W, _luminanceSize.H).MeasureAverageLuminance();
		}
		finally
		{
			_output.Context.Unmap(texture, 0u);
		}
	}

	private GlassBackdrop? ReadBackdrop((int X, int Y, int W, int H) region, (int X, int Y, int W, int H) whole, float blurSigma, float scale)
	{
		var texture = CopyToStaging(region, ref _staging, ref _stagingSize, out var left, out var top);
		if (texture is null)
		{
			return null;
		}
		var (width, height) = _stagingSize;
		bool isCropped = region != whole;
		float previousLuminance = _luminance;
		if (isCropped && _luminanceDirty && ScreenCaptureService.GetTimestamp() >= _nextLuminanceCheck)
		{
			UpdateLuminance(whole);
			if (MathF.Abs(_luminance - previousLuminance) < LuminanceChangeThreshold)
			{
				_luminance = previousLuminance;
			}
		}
		ID3D11DeviceContext context = _output.Context;
		MappedSubresource mapped = context.Map(texture, 0u);
		try
		{
			var frame = new BgraFrame(mapped.DataPointer, (int)mapped.RowPitch, width, height);
			ulong fingerprint = frame.ComputeSampledFrameFingerprint();
			if (fingerprint == _lastFingerprint && (left, top) == _lastOrigin && _luminance == previousLuminance)
			{
				return null;
			}
			_lastFingerprint = fingerprint;
			_lastOrigin = (left, top);
			using var image = frame.WrapOpaquePixels();
			if (!isCropped)
			{
				_luminance = frame.MeasureAverageLuminance();
			}
			return BackdropBlur.Create(image, new SKPointI(left, top), _luminance, blurSigma, scale, frame.MeasureBlackPixelRatio());
		}
		finally
		{
			context.Unmap(texture, 0u);
		}
	}

	public void Dispose()
	{
		lock (_output)
		{
			if (!_disposed)
			{
				_disposed = true;
				_staging?.Dispose();
				_staging = null;
				_luminanceTexture?.Dispose();
				_luminanceTexture = null;
				_output.ReleaseReference();
			}
		}
	}
}
