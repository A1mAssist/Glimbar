using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Platform.Interop;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using WinRT;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace Glimbar.Platform.Graphics;

internal static class WindowCaptureService
{
	public sealed class WindowCaptureSession : IDisposable
	{
		private readonly nint _hwnd;

		private GraphicsCaptureItem? _item;

		private Direct3D11CaptureFramePool? _framePool;

		private GraphicsCaptureSession? _session;

		private SizeInt32 _contentSize;

		private Direct3D11CaptureFrame? _frame;

		private ID3D11Texture2D? _texture;

		private (int W, int H) _usableTextureSize;

		private bool _disposed;

		private static int _failureCount;

		private static bool _borderWarningLogged;

		private WindowCaptureSession(nint hwnd)
		{
			_hwnd = hwnd;
		}

		public static WindowCaptureSession? Create(nint hwnd)
		{
			var session = new WindowCaptureSession(hwnd);
			try
			{
				IWindowCaptureItemInterop interop = GraphicsCaptureItem.As<IWindowCaptureItemInterop>();
				var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
				int hresult = interop.CreateForWindow(hwnd, ref itemId, out var itemPointer);
				if (hresult < 0 || itemPointer == 0)
				{
					string message = Marshal.GetPInvokeErrorMessage(hresult);
					string reason = string.IsNullOrEmpty(message) ? $"0x{hresult:X8}" : message;
					Fail(session, hwnd, reason);
					return null;
				}
				try
				{
					session._item = MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPointer);
				}
				finally
				{
					Marshal.Release(itemPointer);
				}
				session._contentSize = session._item.Size;
				session._framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(_direct3DDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, session._contentSize);
				session._session = session._framePool.CreateCaptureSession(session._item);
				session._session.IsCursorCaptureEnabled = false;
				TryEnableBorderless(session._session);
				session._session.StartCapture();
			}
			catch (Exception exception)
			{
				Fail(session, hwnd, exception.Message.Trim());
				return null;
			}
			return session;
		}

		private static void Fail(WindowCaptureSession session, nint hwnd, string reason)
		{
			session.Dispose();
			if (++_failureCount <= 5)
			{
				PlatformLog.Log($"Glass: window 0x{hwnd:X} cannot be captured ({reason})");
			}
		}

		private unsafe static void TryEnableBorderless(GraphicsCaptureSession session)
		{
			nint pUnk = MarshalInspectable<object>.FromManaged(session);
			try
			{
				int hresult = Marshal.QueryInterface(pUnk, new Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE"), out var ppv);
				if (hresult < 0)
				{
					if (!_borderWarningLogged)
					{
						_borderWarningLogged = true;
						PlatformLog.Log($"Glass: window capture keeps its border here (0x{hresult:X8})");
					}
					return;
				}
				try
				{
					hresult = ((delegate* unmanaged[Stdcall]<nint, byte, int>)(*(IntPtr*)((nint)(*(IntPtr*)ppv) + (nint)7 * (nint)sizeof(delegate* unmanaged[Stdcall]<nint, byte, int>))))(ppv, 0);
					if (hresult < 0 && !_borderWarningLogged)
					{
						_borderWarningLogged = true;
						PlatformLog.Log($"Glass: window capture border could not be turned off (0x{hresult:X8})");
					}
				}
				finally
				{
					Marshal.Release(ppv);
				}
			}
			finally
			{
				Marshal.Release(pUnk);
			}
		}

		public (ID3D11Texture2D Texture, int Width, int Height)? CurrentFrame => _texture is null
			? null : (_texture, _usableTextureSize.W, _usableTextureSize.H);
		public long FrameNumber { get; private set; }

		public void Poll()
		{
			if (_disposed || _framePool is not { } pool)
			{
				return;
			}
			Direct3D11CaptureFrame nextFrame = pool.TryGetNextFrame();
			while (nextFrame is not null)
			{
				OnFrameArrived(pool, nextFrame);
				nextFrame = pool.TryGetNextFrame();
			}
		}

		private void OnFrameArrived(Direct3D11CaptureFramePool pool, Direct3D11CaptureFrame frame)
		{
			FrameNumber = Interlocked.Increment(ref FramesReceived);
			ReleaseFrame();
			_frame = frame;
			SizeInt32 contentSize = frame.ContentSize;
			_texture = GetTexture(frame);
			Texture2DDescription description = _texture.Description;
			_usableTextureSize = (W: Math.Min(contentSize.Width, (int)description.Width), H: Math.Min(contentSize.Height, (int)description.Height));
			if (contentSize.Width != _contentSize.Width || contentSize.Height != _contentSize.Height)
			{
				_contentSize = contentSize;
				pool.Recreate(_direct3DDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, contentSize);
			}
		}

		private unsafe static ID3D11Texture2D GetTexture(Direct3D11CaptureFrame frame)
		{
			IObjectReference nativeObject = ((IWinRTObject)frame.Surface).NativeObject;
			try
			{
				Guid surfaceAccessId = new Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
				Marshal.ThrowExceptionForHR(Marshal.QueryInterface(nativeObject.ThisPtr, in surfaceAccessId, out var surfaceAccess));
				try
				{
					Guid textureId = typeof(ID3D11Texture2D).GUID;
					nint texturePtr = default;
					Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(IntPtr*)((nint)(*(IntPtr*)surfaceAccess) + (nint)3 * (nint)sizeof(nint))))(surfaceAccess, &textureId, &texturePtr));
					return new ID3D11Texture2D(texturePtr);
				}
				finally
				{
					Marshal.Release(surfaceAccess);
				}
			}
			finally
			{
				nativeObject.Dispose();
			}
		}

		private static void CloseCaptureObject(IDisposable? resource)
		{
			try
			{
				resource?.Dispose();
			}
			catch (Exception ex)
			{
				// A closed WinRT object must not block release of the rest of the session.
				if (Interlocked.Increment(ref _closeFailures) <= 5)
					PlatformLog.Log("Glass: closing a window capture resource failed: " + ex.Message);
			}
		}

		private static int _closeFailures;

		private void ReleaseFrame()
		{
			_texture?.Dispose();
			_texture = null;
			CloseCaptureObject(_frame);
			_frame = null;
		}

		public void Dispose()
		{
			_disposed = true;
			ReleaseFrame();
			CloseCaptureObject(_session);
			CloseCaptureObject(_framePool);
			_session = null;
			_framePool = null;
			_item = null;
		}
	}

	[ComImport]
	[System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IWindowCaptureItemInterop
	{
		[PreserveSig]
		int CreateForWindow(nint hwnd, ref Guid interfaceId, out nint captureItem);

		[PreserveSig]
		int CreateForMonitor(nint monitor, ref Guid interfaceId, out nint captureItem);
	}

	private const long SessionIdleTimeoutMs = 4000L;
	private const long CreationRetryMs = 1000L;

	public static readonly object CaptureLock = new object();

	private static readonly SessionCache<WindowCaptureSession> _sessions = new(WindowCaptureSession.Create);

	// Accessed under CaptureLock. Only a live session has a sliding idle deadline.
	internal sealed class SessionCache<T>(Func<nint, T?> create) where T : class, IDisposable
	{
		private readonly Dictionary<nint, (T? Session, long Deadline)> _entries = new();

		internal int ActiveCount => _entries.Values.Count(entry => entry.Session != null);
		internal bool IsEmpty => _entries.Count == 0;

		internal T? Get(nint hwnd, long now)
		{
			if (_entries.TryGetValue(hwnd, out var entry))
			{
				if (now < entry.Deadline)
				{
					if (entry.Session != null)
						_entries[hwnd] = (entry.Session, now + SessionIdleTimeoutMs);
					return entry.Session;
				}
				entry.Session?.Dispose();
				_entries.Remove(hwnd);
			}
			var session = create(hwnd);
			_entries[hwnd] = (session, now + (session == null ? CreationRetryMs : SessionIdleTimeoutMs));
			return session;
		}

		internal void Expire(long now, Func<nint, bool> isWindow)
		{
			foreach (var (hwnd, entry) in _entries)
			{
				if (now < entry.Deadline && isWindow(hwnd)) continue;
				_entries.Remove(hwnd);
				entry.Session?.Dispose();
			}
		}

		internal void Clear()
		{
			foreach (var entry in _entries.Values) entry.Session?.Dispose();
			_entries.Clear();
		}
	}

	private static ID3D11Device? _d3dDevice;

	private static Luid _adapterLuid;

	public static int DeviceGeneration { get; private set; }

	private static ID3D11DeviceContext? _immediateContext;

	private static IDirect3DDevice? _direct3DDevice;

	private static bool? _captureAllowed;

	private static long _lastCleanupTicks;

	public static long FramesReceived;

	private static volatile bool _glassInRecordingsEnabled;

	private const int CleanupIntervalMs = 2000;

	private static Timer? _cleanupTimer;

	public static bool SetGlassInRecordingsEnabled(bool enabled)
	{
		if (_glassInRecordingsEnabled == enabled)
		{
			return false;
		}
		lock (CaptureLock)
		{
			_glassInRecordingsEnabled = enabled;
			_captureAllowed = null;
		}
		return true;
	}

	public static bool IsWindowCaptureEnabled()
	{
		bool? cachedResult = _captureAllowed;
		if (cachedResult.HasValue)
		{
			return cachedResult == true;
		}
		lock (CaptureLock)
		{
			bool valueOrDefault = _captureAllowed == true;
			bool result;
			if (!_captureAllowed.HasValue)
			{
				valueOrDefault = IsCaptureSupported();
				_captureAllowed = valueOrDefault;
				result = valueOrDefault;
			}
			else
			{
				result = valueOrDefault;
			}
			return result;
		}
	}

	private static bool IsCaptureSupported()
	{
		try
		{
			if (Environment.GetEnvironmentVariable("GLIMBAR_SCREEN_GLASS") == "1")
			{
				return LogScreenCaptureFallback("GLIMBAR_SCREEN_GLASS=1");
			}
			if (Environment.OSVersion.Version.Build < 22000)
			{
				return LogScreenCaptureFallback("Windows 10 draws a border round captured windows");
			}
			if (WindowsPackageIdentity.IsPackaged && !_glassInRecordingsEnabled)
			{
				return LogScreenCaptureFallback("a packaged copy hides Windows' capture border only with the person's permission");
			}
			if (!GraphicsCaptureSession.IsSupported())
			{
				return LogScreenCaptureFallback("window capture is not supported here");
			}
			if (!ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
			{
				return LogScreenCaptureFallback("borderless window capture is not available");
			}
			PlatformLog.Log("Glass: sees the windows behind it one by one (window capture); Glimbar stays in captures");
			return true;
		}
		catch (Exception exception)
		{
			return LogScreenCaptureFallback(exception.Message);
		}
	}

	public static ID3D11DeviceContext ImmediateContext
	{
		get
		{
			EnsureDevice();
			return _immediateContext;
		}
	}

	public static ID3D11Device CaptureDevice
	{
		get
		{
			EnsureDevice();
			return _d3dDevice;
		}
	}

	[MemberNotNull(nameof(_d3dDevice), nameof(_immediateContext), nameof(_direct3DDevice))]
	private static void EnsureDevice()
	{
		if (_d3dDevice is not null && _immediateContext is not null && _direct3DDevice is not null) return;

		D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
			[FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out ID3D11Device? device).CheckError();
		if (device is null) throw new InvalidOperationException("No Direct3D 11 device.");
		ID3D11DeviceContext? context = null;
		try
		{
			using (var protection = device.QueryInterfaceOrNull<ID3D11Multithread>())
			{
				protection?.SetMultithreadProtected(true);
			}
			context = device.ImmediateContext;
			using var dxgi = device.QueryInterface<IDXGIDevice>();
			using var adapter = dxgi.GetAdapter();
			var luid = adapter.Description.Luid;
			Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var pointer));
			try
			{
				_direct3DDevice = MarshalInterface<IDirect3DDevice>.FromAbi(pointer)
					?? throw new InvalidOperationException("No WinRT Direct3D device.");
			}
			finally
			{
				Marshal.Release(pointer);
			}
			_adapterLuid = luid;
			_immediateContext = context;
			_d3dDevice = device;
			DeviceGeneration++;
		}
		catch
		{
			context?.Dispose();
			device.Dispose();
			throw;
		}
	}

	public static void ResetDeviceIfAdapterChanged()
	{
		lock (CaptureLock)
		{
			if (_d3dDevice is null)
			{
				return;
			}
			try
			{
				using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
				if (factory.EnumAdapters1(0u, out var adapter).Failure || adapter is null)
				{
					return;
				}
				using (adapter)
				{
					AdapterDescription1 description = adapter.Description1;
					if (description.Luid.Equals(_adapterLuid))
					{
						return;
					}
					PlatformLog.Log("Glass: its window captures move to " + description.Description.Trim() + ", the main screen's chip now");
				}
			}
			catch (Exception exception) when (exception is SharpGenException or InvalidOperationException)
			{
				return;
			}
			ReleaseDevice();
		}
	}

	private static void ReleaseDevice()
	{
		DisposeAllSessions();
		_direct3DDevice?.Dispose();
		_direct3DDevice = null;
		_immediateContext?.Dispose();
		_immediateContext = null;
		_d3dDevice?.Dispose();
		_d3dDevice = null;
	}

	// Check the device and expire sessions once, before borrowing any textures under CaptureLock.
	internal static long BeginWindowRead()
	{
		ID3D11Device? device = _d3dDevice;
		if (device is not null && device.DeviceRemovedReason.Failure)
		{
			ReleaseDevice();
		}
		EnsureDevice();
		long nowTicks = Environment.TickCount64;
		if (nowTicks - _lastCleanupTicks > 1000)
		{
			ExpireSessions(nowTicks);
		}
		_cleanupTimer ??= new Timer(_ => CleanupIdleSessions(), null, CleanupIntervalMs, CleanupIntervalMs);
		return nowTicks;
	}

	internal static WindowCaptureSession? GetSession(nint hwnd, long nowTicks) => _sessions.Get(hwnd, nowTicks);

	private static void CleanupIdleSessions()
	{
		lock (CaptureLock)
		{
			ExpireSessions(Environment.TickCount64);
			if (_sessions.IsEmpty)
			{
				_cleanupTimer?.Dispose();
				_cleanupTimer = null;
			}
		}
	}

	private static void ExpireSessions(long nowTicks)
	{
		_lastCleanupTicks = nowTicks;
		_sessions.Expire(nowTicks, IsWindow);
	}

	public static int GetActiveSessionCount()
	{
		lock (CaptureLock)
		{
			return _sessions.ActiveCount;
		}
	}

	public static void DisposeAllSessions()
	{
		lock (CaptureLock)
		{
			_sessions.Clear();
		}
	}

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice", ExactSpelling = true)]
	private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

	internal static bool LogScreenCaptureFallback(string reason)
	{
		PlatformLog.Log("Glass: reads the screen (" + reason + ")");
		return false;
	}
}
