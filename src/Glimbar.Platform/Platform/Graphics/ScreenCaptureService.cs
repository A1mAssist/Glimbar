using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Graphics;

internal sealed class ScreenCaptureService : IDisposable
{
	private sealed class DesktopDuplicationOutput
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
				bool needsCopy = hasFrame && (region != _lastRegion || (region != whole && _luminanceDirty && GetTimestamp() >= _nextLuminanceCheck));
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
				long captureStartTicks = GetTimestamp();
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
					LastCaptureSeconds = (double)(GetTimestamp() - captureStartTicks) / (double)Stopwatch.Frequency;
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
			_nextLuminanceCheck = GetTimestamp() + ScreenCaptureService.SecondsToStopwatchTicks(LuminanceCheckIntervalSeconds);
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
			if (isCropped && _luminanceDirty && GetTimestamp() >= _nextLuminanceCheck)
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

	private sealed class GdiScreenCapture : IDisposable
	{
		private const uint SourceCopy = 0x00CC0020;
		private GdiCaptureBuffer? _buffer;
		private ulong _lastFingerprint;

		public double LastCaptureSeconds { get; private set; }

		public GlassBackdrop? CaptureGlassBackdrop((int X, int Y, int W, int H) region, float blurSigma, float scale)
		{
			long start = GetTimestamp();
			try
			{
				return CaptureRegion(region, blurSigma, scale);
			}
			finally
			{
				LastCaptureSeconds = (double)(GetTimestamp() - start) / Stopwatch.Frequency;
			}
		}

		private GlassBackdrop? CaptureRegion((int X, int Y, int W, int H) region, float blurSigma, float scale)
		{
			if (region.W < 2 || region.H < 2)
			{
				return null;
			}
			nint screenDc = GetDC(0);
			if (screenDc == 0)
			{
				return null;
			}
			try
			{
				if (_buffer == null || _buffer.Frame.Width != region.W || _buffer.Frame.Height != region.H)
				{
					DisposeNativeResources();
					_buffer = GdiCaptureBuffer.Create(region.W, region.H, screenDc);
					InvalidateFrameFingerprint();
				}
				if (_buffer == null || !_buffer.TryDraw(dc => BitBlt(dc, 0, 0, region.W, region.H, screenDc, region.X, region.Y, SourceCopy)))
				{
					return null;
				}
			}
			finally
			{
				ReleaseDC(0, screenDc);
			}
			BgraFrame frame = _buffer.Frame;
			ulong fingerprint = frame.ComputeSampledFrameFingerprint() ^ (uint)region.X ^ ((ulong)(uint)region.Y << 32);
			if (fingerprint == _lastFingerprint)
			{
				return null;
			}
			_lastFingerprint = fingerprint;
			using var image = frame.WrapOpaquePixels();
			return BackdropBlur.Create(image, new SKPointI(region.X, region.Y), frame.MeasureAverageLuminance(),
				blurSigma, scale, frame.MeasureBlackPixelRatio());
		}

		public void InvalidateFrameFingerprint() => _lastFingerprint = 0;

		public void DisposeNativeResources()
		{
			_buffer?.Dispose();
			_buffer = null;
		}

		public void Dispose() => DisposeNativeResources();

		[DllImport("user32.dll", EntryPoint = "GetDC")]
		private static extern nint GetDC(nint hwnd);

		[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
		private static extern int ReleaseDC(nint hwnd, nint hdc);

		[DllImport("gdi32.dll", EntryPoint = "BitBlt")]
		private static extern bool BitBlt(nint destDc, int x, int y, int width, int height, nint sourceDc, int sourceX, int sourceY, uint rop);
	}

	public const float DefaultBlurSigma = 2.2f;

	private readonly Thread _captureThread;

	private volatile bool _running = true;

	private volatile GlassBackdrop? _currentBackdrop;

	private readonly Dictionary<GlassBackdrop, int> _frameReferenceCounts = new Dictionary<GlassBackdrop, int>(ReferenceEqualityComparer.Instance);

	private readonly AutoResetEvent _captureSignal = new AutoResetEvent(initialState: false);

	private (int X, int Y, int W, int H) _captureBounds;

	private (int X, int Y, int W, int H)? _cropBounds;

	private volatile bool _cropChanged;

	private const double DuplicationRetryDelaySeconds = 30.0;

	private const double PausedDuplicationReleaseDelaySeconds = 10.0;

	public double IdleFps { get; set; } = 12.0;

	private const double ActiveCaptureTimeBudgetFraction = 0.12;

	private const double IdleCaptureTimeBudgetFraction = 0.04;

	private const double UnchangedFrameRateLimit = 4.0;

	private const double MinimumAdaptiveFrameRate = 2.0;

	private const double UnchangedFrameThresholdSeconds = 3.0;

	private const double WallpaperVisibilityCheckIntervalSeconds = 1.0;

	public static double QualityScale { get; set; } = 1.0;

	public float BlurSigma { get; set; } = 2.2f;

	public float BlurScale { get; set; } = 1f;

	public bool UseVolumeBasedBlur { get; set; }

	private readonly object _gate = new object();

	public event Action? BackdropChanged;

	public double TargetFps { get; set; } = 30.0;

	private volatile bool _paused;

	private static volatile bool _pausedForScreenshot;

	private static volatile bool _pausedForCardRecorder;

	public static volatile int WallpaperFrameIntervalMs = 83;

	private static int _capturesInProgress;

	public int Padding { get; set; }

	private readonly Func<(int X, int Y, int W, int H)>? _regionSource;

	private nint _waitableTimer;

	private nint[]? _waitHandles;

	private static int _duplicationRetryLogCount;

	public bool FreezeBackdrop { get; set; }

	private const float BlackFrameLuminanceThreshold = 0.004f;

	private const float PreviousFrameLuminanceThreshold = 0.04f;

	private static int _blackBlockFallbackLogCount;

	private const long BlackFrameHoldMs = 1500L;

	private readonly BlackFrameHold _blackFrameHold = new();

	internal sealed class BlackFrameHold
	{
		private long? _deadline;
		private bool _resuming;

		internal bool NeedsRead(long nowMs) => _deadline is long deadline && nowMs >= deadline;

		internal void CancelDeadline() => _deadline = null;

		internal void Resume()
		{
			CancelDeadline();
			_resuming = true;
		}

		internal bool ShouldHold(float previous, float next, long nowMs)
		{
			if (_resuming)
			{
				_resuming = false;
				return false;
			}
			if (next < BlackFrameLuminanceThreshold && previous >= PreviousFrameLuminanceThreshold)
			{
				_deadline ??= nowMs + BlackFrameHoldMs;
				if (!NeedsRead(nowMs)) return true;
			}
			CancelDeadline();
			return false;
		}
	}

	private const string GlassLogTag = "glass";

	private const double ResumeTraceDurationSeconds = 1.5;

	private const long SlowResumeThresholdMs = 250L;

	private static int _resumeLogCount;

	public GlassBackdrop? CurrentBackdrop => _currentBackdrop;

	public CapturedFrame AcquireFrame()
	{
		lock (_gate)
		{
			GlassBackdrop? backdrop = _currentBackdrop;
			if (backdrop is null)
			{
				return default;
			}
			_frameReferenceCounts[backdrop] = _frameReferenceCounts.GetValueOrDefault(backdrop) + 1;
			return new CapturedFrame(this, backdrop);
		}
	}

	internal void ReleaseFrame(GlassBackdrop? backdrop)
	{
		if (backdrop is null)
		{
			return;
		}
		lock (_gate)
		{
			if (!_frameReferenceCounts.TryGetValue(backdrop, out var references))
			{
				return;
			}
			if (references > 1)
			{
				_frameReferenceCounts[backdrop] = references - 1;
				return;
			}
			_frameReferenceCounts.Remove(backdrop);
			if ((object)backdrop != _currentBackdrop)
			{
				backdrop.Image.Dispose();
			}
		}
	}

	public bool IsPaused()
	{
		return _paused;
	}

	public void SetPaused(bool paused)
	{
		bool wasPaused = _paused;
		_paused = paused;
		if (wasPaused && !paused && _running)
		{
			_captureSignal.Set();
		}
	}

	public static bool IsPausedForScreenshot()
	{
		return _pausedForScreenshot;
	}

	public static void SetPausedForScreenshot(bool paused)
	{
		_pausedForScreenshot = paused;
	}

	public static bool IsPausedForCardRecorder()
	{
		return _pausedForCardRecorder;
	}

	public static void SetPausedForCardRecorder(bool paused)
	{
		_pausedForCardRecorder = paused;
	}

	private static bool IsCaptureSuppressed()
	{
		if (!_pausedForScreenshot)
		{
			return _pausedForCardRecorder;
		}
		return true;
	}

	public static async Task<bool> WaitForCapturesToFinishAsync(TimeSpan timeout)
	{
		long deadline = GetTimestamp() + SecondsToStopwatchTicks(timeout.TotalSeconds);
		while (Volatile.Read(in _capturesInProgress) > 0)
		{
			if (GetTimestamp() >= deadline)
			{
				return false;
			}
			await Task.Delay(4).ConfigureAwait(continueOnCapturedContext: false);
		}
		return true;
	}

	public ScreenCaptureService(Func<(int X, int Y, int W, int H)> regionSource)
		: this(0, 0, 0, 0)
	{
		_regionSource = regionSource;
	}

	public ScreenCaptureService(int x, int y, int width, int height)
	{
		_captureBounds = (X: x, Y: y, W: width, H: height);
		_captureThread = new Thread(RunCaptureLoop)
		{
			IsBackground = true,
			Name = "Glimbar glass backdrop",
			Priority = ThreadPriority.BelowNormal
		};
		_captureThread.Start();
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		lock (_gate)
		{
			_captureBounds = (X: x, Y: y, W: width, H: height);
		}
	}

	public void SetCrop((int X, int Y, int W, int H)? shown)
	{
		lock (_gate)
		{
			if (shown == _cropBounds)
			{
				return;
			}
			_cropBounds = shown;
		}
		_cropChanged = true;
		_captureSignal.Set();
	}

	private static long GetTimestamp()
	{
		return Stopwatch.GetTimestamp();
	}

	private static long SecondsToStopwatchTicks(double seconds)
	{
		return (long)(seconds * (double)Stopwatch.Frequency);
	}

	private void WaitForCaptureSignalOrTimeoutMilliseconds(int timeoutMs)
	{
		_captureSignal.WaitOne(timeoutMs);
	}

	private void WaitForCaptureSignalOrTimeoutTicks(long timeoutTicks)
	{
		int timeoutMs = (int)Math.Ceiling((double)timeoutTicks * 1000.0 / (double)Stopwatch.Frequency);
		if (_waitableTimer == 0)
		{
			_waitableTimer = Win32NativeApi.CreateWaitableTimerEx((nint)0, (nint)0, 2u, 2031619u);
			if (_waitableTimer != 0)
			{
				_waitHandles = [_captureSignal.SafeWaitHandle.DangerousGetHandle(), _waitableTimer];
			}
		}
		long relativeDueTime = -(long)((double)timeoutTicks * 10000000.0 / (double)Stopwatch.Frequency);
		if (_waitableTimer == 0 || relativeDueTime >= 0 || !Win32NativeApi.SetWaitableTimer(_waitableTimer, ref relativeDueTime, 0, 0, 0, false))
		{
			WaitForCaptureSignalOrTimeoutMilliseconds(timeoutMs);
			return;
		}
		WaitForMultipleObjects(2u, _waitHandles!, false, (uint)(timeoutMs + 50));
	}

	[DllImport("kernel32.dll", EntryPoint = "WaitForMultipleObjects")]
	private static extern uint WaitForMultipleObjects(uint count, nint[] handles, [MarshalAs(UnmanagedType.Bool)] bool waitAll, uint timeoutMs);

	private void RunCaptureLoop()
	{
		DesktopDuplicationCoordinator? duplication = null;
		GdiScreenCapture? screenCopy = null;
		SeeThroughWindowCapture? windowCapture = null;
		long retryAtTicks = 0L;
		string lastMonitorDevice = "";
		int duplicationFailures = 0;
		long? pauseStartedAt = null;
		long lastCapture = 0L;
		int failures = 0;
		int unchangedFrames = 0;
		bool traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		double averageSeconds = 0.0;
		long lastChangeTime = GetTimestamp();
		(float Sigma, float Scale) blur = (BlurSigma, BlurScale);
		long readCount = 0L;
		long newFrameCount = 0L;
		long readTicks = 0L;
		long nextTraceTime = GetTimestamp() + SecondsToStopwatchTicks(3.0);
		bool overWallpaper = false;
		bool? overlayDetected = null;
		long nextWallpaperCheck = 0L;
		WindowBackdropCapture? wallpaperCapture = null;
		long resumeTime = 0L;
		int resumeAttempts = 0;
		int blackFrames = 0;
		int replacedFrames = 0;
		long resumeTraceStart = 0L;
		object? previousSource = null;
		WallpaperHostWindows? previousPlayer = null;
		(int, int, int, int) previousBounds = default;
		(int, int, int, int)? previousCrop = null;
		bool wasFrozen = false;
		while (_running)
		{
			try
			{
				if (IsCaptureSuppressed())
				{
					_blackFrameHold.CancelDeadline();
					previousSource = null;
					WaitForCaptureSignalOrTimeoutMilliseconds(40);
					continue;
				}
				if (IsPaused())
				{
					if (!pauseStartedAt.HasValue)
					{
						_blackFrameHold.CancelDeadline();
						previousSource = null;
						pauseStartedAt = GetTimestamp();
						screenCopy?.DisposeNativeResources();
						windowCapture?.ReleaseBuffers();
						wallpaperCapture?.ReleaseBuffers();
					}
					else if (duplication != null && GetTimestamp() - pauseStartedAt > SecondsToStopwatchTicks(PausedDuplicationReleaseDelaySeconds))
					{
						duplication.Dispose();
						duplication = null;
					}
					WaitForCaptureSignalOrTimeoutMilliseconds(250);
					continue;
				}
				if (pauseStartedAt.HasValue)
				{
					unchangedFrames = 0;
					lastChangeTime = GetTimestamp();
					nextWallpaperCheck = 0L;
					_blackFrameHold.Resume();
					resumeTime = (resumeTraceStart = GetTimestamp());
					resumeAttempts = (blackFrames = (replacedFrames = 0));
				}
				pauseStartedAt = null;
				(int, int, int, int)? region = null;
				(int, int, int, int) bounds;
				if (_regionSource != null)
				{
					bounds = _regionSource();
				}
				else
				{
					lock (_gate)
					{
						bounds = _captureBounds;
						region = _cropBounds;
					}
				}
				if (bounds.Item3 < 2 || bounds.Item4 < 2)
				{
					previousSource = null;
					WaitForCaptureSignalOrTimeoutMilliseconds(100);
					continue;
				}
				(int X, int Y, int W, int H) visibleBounds = bounds;
				bounds = PadAndClipToVirtualScreen(bounds, Padding);
				int centerX = bounds.Item1 + bounds.Item3 / 2;
				int centerY = bounds.Item2 + bounds.Item4 / 2;
				if (WindowCaptureService.IsWindowCaptureEnabled())
				{
					if (windowCapture == null)
					{
						windowCapture = new SeeThroughWindowCapture();
						duplication?.Dispose();
						duplication = null;
						screenCopy?.DisposeNativeResources();
						screenCopy = null;
					}
				}
				else if (windowCapture != null)
				{
					windowCapture.Dispose();
					windowCapture = null;
				}
				if (duplication != null && !duplication.ContainsPoint(centerX, centerY))
				{
					duplication.Dispose();
					duplication = null;
				}
				if (windowCapture == null && duplication == null)
				{
					string monitorDevice = Win32NativeApi.GetMonitorAtPoint(centerX, centerY)?.Device ?? "";
					if (monitorDevice != lastMonitorDevice)
					{
						lastMonitorDevice = monitorDevice;
						retryAtTicks = 0L;
					}
					if (screenCopy == null || (GetTimestamp() >= retryAtTicks && !DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice)))
					{
						DesktopDuplicationCoordinator? candidate = TryAcquireDesktopDuplication(centerX, centerY, monitorDevice, ref retryAtTicks);
						if (candidate != null)
						{
							screenCopy?.Dispose();
							screenCopy = null;
							duplication = candidate;
							averageSeconds = 0.0;
						}
						else if (screenCopy == null)
						{
							screenCopy = new GdiScreenCapture();
						}
					}
				}
				bool idle = (double)unchangedFrames > TargetFps;
				double frameRate = (idle ? Math.Min(IdleFps, TargetFps) : TargetFps);
				if ((double)(GetTimestamp() - lastChangeTime) / (double)Stopwatch.Frequency > 3.0)
				{
					frameRate = Math.Min(frameRate, UnchangedFrameRateLimit);
				}
				var playerSource = WallpaperHostWindows.Current;
				if (!ReferenceEquals(previousPlayer, playerSource))
				{
					nextWallpaperCheck = 0;
					overWallpaper = false;
					overlayDetected = null;
				}
				if (playerSource is not null)
				{
					if (GetTimestamp() >= nextWallpaperCheck)
					{
						overWallpaper = OverlayWindowLocator.IsPointUncovered(centerX, centerY);
						overlayDetected = null;
						nextWallpaperCheck = GetTimestamp() + SecondsToStopwatchTicks(1.0);
					}
					if (overWallpaper)
					{
						frameRate = Math.Min(frameRate, 1000.0 / (double)Math.Max(1, WallpaperFrameIntervalMs));
					}
				}
				if (averageSeconds > 0.0)
				{
					frameRate = Math.Min(frameRate, Math.Max(MinimumAdaptiveFrameRate,
						(idle ? IdleCaptureTimeBudgetFraction : ActiveCaptureTimeBudgetFraction) * QualityScale / averageSeconds));
				}
				long frameIntervalTicks = (long)((double)Stopwatch.Frequency / Math.Max(1.0, frameRate));
				long remainingTicks = lastCapture + frameIntervalTicks - GetTimestamp();
				while (remainingTicks > 0 && _running && !_cropChanged)
				{
					WaitForCaptureSignalOrTimeoutTicks(remainingTicks);
					remainingTicks = lastCapture + frameIntervalTicks - GetTimestamp();
				}
				if (!_running)
				{
					break;
				}
				if (_cropChanged)
				{
					_cropChanged = false;
					lock (_gate)
					{
						region = _cropBounds;
					}
				}
				GlassBlurLook glassBlurLook = DisplayColorFilter.BlurLook;
				(float Sigma, float Scale) requestedBlur = UseVolumeBasedBlur
					? (glassBlurLook.Sigma, glassBlurLook.Scale)
					: (BlurSigma, BlurScale);
				object? source = (object?)windowCapture ?? (object?)screenCopy ?? duplication;
				bool frozen = FreezeBackdrop;
				bool changed = requestedBlur != blur || !ReferenceEquals(previousSource, source) ||
					!ReferenceEquals(previousPlayer, playerSource) || previousBounds != bounds || previousCrop != region || wasFrozen != frozen;
				if (changed)
				{
					_blackFrameHold.CancelDeadline();
					previousSource = source;
					previousPlayer = playerSource;
					previousBounds = bounds;
					previousCrop = region;
					wasFrozen = frozen;
					blur = requestedBlur;
				}
				// The backend remembered a frame we withheld. Read it once more even on a static desktop.
				if (changed || _blackFrameHold.NeedsRead(Environment.TickCount64))
				{
					screenCopy?.InvalidateFrameFingerprint();
					duplication?.ResetFrameFingerprint();
					windowCapture?.ResetFrameFingerprint();
				}
				long readStart = GetTimestamp();
				Interlocked.Increment(ref _capturesInProgress);
				GlassBackdrop? backdrop;
				double captureSeconds;
				try
				{
					if (IsCaptureSuppressed() || IsPaused()) continue;
					if (windowCapture is not null)
					{
						backdrop = windowCapture.CaptureGlassBackdrop(bounds, blur.Sigma, blur.Scale);
						captureSeconds = windowCapture.CaptureDurationSeconds;
					}
					else if (screenCopy is not null)
					{
						backdrop = screenCopy.CaptureGlassBackdrop(bounds, blur.Sigma, blur.Scale);
						captureSeconds = screenCopy.LastCaptureSeconds;
					}
					else if (duplication is not null)
					{
						backdrop = duplication.CaptureGlassBackdrop(region ?? bounds, bounds, blur.Sigma, blur.Scale);
						captureSeconds = duplication.LastCaptureSeconds;
					}
					else
					{
						throw new InvalidOperationException("No screen capture source is available.");
					}
				}
				finally
				{
					Interlocked.Decrement(ref _capturesInProgress);
				}
				if (screenCopy is null) duplicationFailures = 0;
				lastCapture = GetTimestamp();
				if (captureSeconds > 0.0)
				{
					averageSeconds = ((averageSeconds == 0.0) ? captureSeconds : (averageSeconds * 0.85 + Math.Min(captureSeconds, 0.25) * 0.15));
				}
				if (traceEnabled)
				{
					readCount++;
					readTicks += lastCapture - readStart;
					if (backdrop is not null)
					{
						newFrameCount++;
					}
					if (lastCapture >= nextTraceTime)
					{
						PlatformLog.Log($"glass: {(double)readCount / 3.0:0.0} looks/s, {(double)newFrameCount / 3.0:0.0} new/s, {((readCount == 0L) ? 0.0 : ((double)readTicks * 1000.0 / (double)Stopwatch.Frequency / (double)readCount)):0.00} ms a look, region {(region ?? bounds).Item3}x{(region ?? bounds).Item4}, {((screenCopy != null) ? "screen copy" : "duplication")}");
						readCount = (newFrameCount = (readTicks = 0L));
						nextTraceTime = lastCapture + Stopwatch.Frequency * 3;
					}
				}
				if (resumeTime != 0L)
				{
					resumeAttempts++;
				}
				bool traceResume = traceEnabled && resumeTraceStart != 0L && lastCapture - resumeTraceStart < SecondsToStopwatchTicks(ResumeTraceDurationSeconds);
				if (traceResume)
				{
					string tracePrefix = $"glass: {(lastCapture - resumeTraceStart) * 1000 / Stopwatch.Frequency} ms after a pause: ";
					string frameDescription;
					if (backdrop is not null)
					{
						frameDescription = $"brightness {backdrop.Luminance:0.000}, {backdrop.BlackShare:P0} pure black";
					}
					else
					{
						frameDescription = "no change";
					}
					PlatformLog.Log(tracePrefix + frameDescription + (overWallpaper ? ", over the own wallpaper" : ""));
				}
				if (backdrop is null)
				{
					unchangedFrames++;
					continue;
				}
				unchangedFrames = 0;
				lastChangeTime = lastCapture;
				var reason = BlackFrameDetector.ClassifyFrame(backdrop.Luminance, backdrop.BlackShare, overWallpaper,
					() => overlayDetected ??= OverlayWindowLocator.IsRectUncovered(visibleBounds.X, visibleBounds.Y, visibleBounds.W, visibleBounds.H));
				if (reason is BlackFrameDetector.Reason.Black or BlackFrameDetector.Reason.Holed)
				{
					GlassBackdrop? replacement = null;
					if (overWallpaper && WallpaperHostWindows.Current is { } player)
					{
						wallpaperCapture ??= new WindowBackdropCapture();
						replacement = CapturePlayerFallback(wallpaperCapture, player, bounds, blur);
					}
					if (replacement is not null)
					{
						if (reason == BlackFrameDetector.Reason.Holed) LogBlackBlockFallback(backdrop.BlackShare);
						backdrop.Image.Dispose();
						backdrop = replacement;
						replacedFrames++;
						if (traceResume) PlatformLog.Log($"glass: the own wallpaper's player stood in, brightness {replacement.Luminance:0.000}");
					}
					else if (reason == BlackFrameDetector.Reason.Black)
					{
						blackFrames++;
					}
				}
				if (IsPaused() || IsCaptureSuppressed())
				{
					previousSource = null;
					_blackFrameHold.CancelDeadline();
					backdrop.Image.Dispose();
					continue;
				}
				if (resumeTime != 0L)
				{
					LogFirstFrameAfterResume(lastCapture - resumeTime, resumeAttempts, blackFrames, replacedFrames);
					resumeTime = 0L;
				}
				PublishBackdrop(backdrop);
				failures = 0;
			}
			catch (Exception exception)
			{
				if (++failures <= 3)
				{
					PlatformLog.Log("Glass backdrop: " + exception.Message);
				}
				if (duplication != null && !DesktopDuplicationCoordinator.IsTransientDuplicationError(exception.HResult) && ++duplicationFailures >= 3)
				{
					DesktopDuplicationCoordinator.MarkOutputUnavailable(lastMonitorDevice, exception.HResult);
					duplicationFailures = 0;
				}
				duplication?.Dispose();
				duplication = null;
				WaitForCaptureSignalOrTimeoutMilliseconds(Math.Min(5000, 500 * failures));
				continue;
			}
		}
		duplication?.Dispose();
		screenCopy?.Dispose();
		windowCapture?.Dispose();
		wallpaperCapture?.Dispose();
		if (_waitableTimer != 0)
		{
			Win32NativeApi.CloseHandle(_waitableTimer);
			_waitableTimer = 0;
			_waitHandles = null;
		}
	}

	private static DesktopDuplicationCoordinator? TryAcquireDesktopDuplication(int screenX, int screenY, string monitorDevice, ref long retryAtTicks)
	{
		if (DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice))
		{
			return null;
		}
		try
		{
			DesktopDuplicationCoordinator? coordinator = DesktopDuplicationCoordinator.AcquireForMonitor(screenX, screenY, monitorDevice);
			if (coordinator == null)
			{
				retryAtTicks = GetTimestamp() + SecondsToStopwatchTicks(30.0);
			}
			return coordinator;
		}
		catch (Exception exception)
		{
			retryAtTicks = GetTimestamp() + SecondsToStopwatchTicks(30.0);
			if (DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice))
			{
				PlatformLog.Log($"Glass backdrop: no desktop duplication for {monitorDevice} (0x{exception.HResult:X8}); copying that screen instead");
			}
			else if (++_duplicationRetryLogCount <= 3)
			{
				PlatformLog.Log($"Glass backdrop: desktop duplication not available now (0x{exception.HResult:X8}); copying the screen, asking again in {30.0:0} s");
			}
			return null;
		}
	}

	public static void ResetCaptureBackends()
	{
		DesktopDuplicationCoordinator.ResetUnavailableOutputs();
		WindowCaptureRegion.InvalidateMonitorBounds();
		WindowCaptureService.ResetDeviceIfAdapterChanged();
	}

	private static (int X, int Y, int W, int H) PadAndClipToVirtualScreen((int X, int Y, int W, int H) rect, int padding)
	{
		int left = Math.Max(rect.X - padding, GetVirtualScreenLeft());
		int top = Math.Max(rect.Y - padding, GetVirtualScreenTop());
		int right = Math.Min(rect.X + rect.W + padding, GetVirtualScreenLeft() + GetVirtualScreenWidth());
		int bottom = Math.Min(rect.Y + rect.H + padding, GetVirtualScreenTop() + GetVirtualScreenHeight());
		return (X: left, Y: top, W: Math.Max(0, right - left), H: Math.Max(0, bottom - top));
	}

	[DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
	private static extern int GetSystemMetrics(int index);

	private static int GetVirtualScreenLeft()
	{
		return GetSystemMetrics(76);
	}

	private static int GetVirtualScreenTop()
	{
		return GetSystemMetrics(77);
	}

	private static int GetVirtualScreenWidth()
	{
		return GetSystemMetrics(78);
	}

	private static int GetVirtualScreenHeight()
	{
		return GetSystemMetrics(79);
	}

	private static GlassBackdrop? CapturePlayerFallback(WindowBackdropCapture capture, WallpaperHostWindows player,
		(int X, int Y, int W, int H) region, (float Blur, float Scale) look)
	{
		var bounds = new NativeRect
		{
			Left = region.X,
			Top = region.Y,
			Right = region.X + region.W,
			Bottom = region.Y + region.H
		};
		return capture.CapturePlayerRegion(player, WallpaperGlassService.StillBackdrop, bounds, look.Blur, look.Scale);
	}

	private static void LogBlackBlockFallback(float blackShare)
	{
		if (Interlocked.Increment(ref _blackBlockFallbackLogCount) <= 3)
		{
			PlatformLog.Log($"Glass backdrop: the screen read came back {blackShare:P0} pure black over Glimbar's own wallpaper alone (black blocks, " + "likely the video on an overlay plane); its player's frame stands in");
		}
	}

	private static void LogFirstFrameAfterResume(long elapsedTicks, int attempts, int blackFrames, int replacedFrames)
	{
		long elapsedMs = elapsedTicks * 1000 / Stopwatch.Frequency;
		if ((elapsedMs > SlowResumeThresholdMs || blackFrames != 0 || replacedFrames != 0) && Interlocked.Increment(ref _resumeLogCount) <= 5)
		{
			PlatformLog.Log($"Glass backdrop: the first new picture after a pause came {elapsedMs} ms after it ended ({attempts} reads, {blackFrames} black, {replacedFrames} from the own wallpaper's player)");
		}
	}

	private void PublishBackdrop(GlassBackdrop nextBackdrop)
	{
		lock (_gate)
		{
			if (!_running)
			{
				nextBackdrop.Image.Dispose();
				return;
			}
			if (ShouldKeepCurrentBackdrop(nextBackdrop))
			{
				nextBackdrop.Image.Dispose();
				return;
			}
			GlassBackdrop? previous = _currentBackdrop;
			_currentBackdrop = nextBackdrop;
			if (previous is not null && !_frameReferenceCounts.ContainsKey(previous))
			{
				previous.Image.Dispose();
			}
		}
		BackdropChanged?.Invoke();
	}

	private bool ShouldKeepCurrentBackdrop(GlassBackdrop nextBackdrop)
	{
		if (_currentBackdrop != null && FreezeBackdrop) return true;
		return _blackFrameHold.ShouldHold(_currentBackdrop?.Luminance ?? 0f, nextBackdrop.Luminance, Environment.TickCount64);
	}

	private void ClearCurrentBackdrop()
	{
		lock (_gate)
		{
			GlassBackdrop? previous = _currentBackdrop;
			_currentBackdrop = null;
			if (previous is not null && !_frameReferenceCounts.ContainsKey(previous))
			{
				previous.Image.Dispose();
			}
		}
	}

	public void Dispose()
	{
		_running = false;
		_captureSignal.Set();
		if (_captureThread.Join(1500))
		{
			_captureSignal.Dispose();
		}
		ClearCurrentBackdrop();
	}
}
