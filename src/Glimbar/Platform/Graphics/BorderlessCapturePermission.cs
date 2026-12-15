using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Platform.Interop;
using WinRT;
using Windows.Foundation;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace Glimbar.Platform.Graphics;

internal static class BorderlessCapturePermission
{
	private const string BorderlessCaptureCapabilityName = "graphicsCaptureWithoutBorder";

	private const string GraphicsCaptureAccessClassName = "Windows.Graphics.Capture.GraphicsCaptureAccess";

	private static readonly Guid _captureAccessIid = new Guid("743ed370-06ec-5040-a58a-901f0f757095");

	private const int BorderlessAccessKind = 0;

	private const long StatusCheckIntervalMs = 30000L;

	private static int _lastStatus = -1;

	private static long _lastCheckTicks;

	public static bool IsSupported()
	{
		if (WindowsPackageIdentity.IsPackaged)
		{
			return Environment.OSVersion.Version.Build >= 22000;
		}
		return false;
	}

	public static bool IsAccessGranted()
	{
		if (!IsSupported())
		{
			return false;
		}
		if (_lastStatus < 0 || Environment.TickCount64 - _lastCheckTicks > 30000)
		{
			_lastCheckTicks = Environment.TickCount64;
			int currentStatus = ((GetCaptureAccessStatus() == AppCapabilityAccessStatus.Allowed) ? 1 : 0);
			if (currentStatus != _lastStatus && _lastStatus >= 0)
			{
				AppLogger.Log("Borderless capture: the permission is now " + ((currentStatus == 1) ? "given" : "taken back"));
			}
			_lastStatus = currentStatus;
		}
		return _lastStatus == 1;
	}

	private static AppCapabilityAccessStatus GetCaptureAccessStatus()
	{
		try
		{
			AppCapabilityAccessStatus result = AppCapability.Create("graphicsCaptureWithoutBorder").CheckAccess();
			if (_lastStatus < 0)
			{
				AppLogger.Log("Borderless capture: Windows says " + result);
			}
			return result;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Borderless capture: could not read the permission: " + exception.Message);
			return AppCapabilityAccessStatus.DeniedBySystem;
		}
	}

	public static async Task<bool> RequestAccessAsync()
	{
		if (!IsSupported())
		{
			return false;
		}
		try
		{
			nint accessOperationPtr = CreateCaptureAccessFactory();
			IAsyncOperation<AppCapabilityAccessStatus> source;
			try
			{
				source = MarshalInterface<IAsyncOperation<AppCapabilityAccessStatus>>.FromAbi(accessOperationPtr);
			}
			finally
			{
				Marshal.Release(accessOperationPtr);
			}
			AppCapabilityAccessStatus appCapabilityAccessStatus = await source.AsTask();
			AppLogger.Log("Borderless capture: asked; Windows answered " + appCapabilityAccessStatus);
			_lastStatus = ((appCapabilityAccessStatus == AppCapabilityAccessStatus.Allowed) ? 1 : 0);
			_lastCheckTicks = Environment.TickCount64;
			return _lastStatus == 1;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Borderless capture: asking failed: " + exception.Message);
			_lastStatus = -1;
			return IsAccessGranted();
		}
	}

	private unsafe static nint CreateCaptureAccessFactory()
	{
		int hresult = WindowsCreateString("Windows.Graphics.Capture.GraphicsCaptureAccess", "Windows.Graphics.Capture.GraphicsCaptureAccess".Length, out var classNameHandle);
		if (hresult < 0)
		{
			Marshal.ThrowExceptionForHR(hresult);
		}
		nint activationFactory;
		try
		{
			Guid captureAccessId = _captureAccessIid;
			hresult = RoGetActivationFactory(classNameHandle, ref captureAccessId, out activationFactory);
		}
		finally
		{
			WindowsDeleteString(classNameHandle);
		}
		if (hresult < 0)
		{
			Marshal.ThrowExceptionForHR(hresult);
		}
		try
		{
			nint result = default;
			hresult = ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)(*(IntPtr*)((nint)(*(IntPtr*)activationFactory) + (nint)6 * (nint)sizeof(nint))))(activationFactory, 0, &result);
			if (hresult < 0)
			{
				Marshal.ThrowExceptionForHR(hresult);
			}
			return result;
		}
		finally
		{
			Marshal.Release(activationFactory);
		}
	}

	public static void OpenPrivacySettings()
	{
		try
		{
			Process.Start(new ProcessStartInfo("ms-settings:privacy-graphicscapturewithoutborder")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Borderless capture: Windows Settings did not open: " + exception.Message);
		}
	}

	[DllImport("combase.dll", CharSet = CharSet.Unicode, EntryPoint = "WindowsCreateString")]
	private static extern int WindowsCreateString(string source, int length, out nint hstring);

	[DllImport("combase.dll", EntryPoint = "WindowsDeleteString")]
	private static extern int WindowsDeleteString(nint hstring);

	[DllImport("combase.dll", EntryPoint = "RoGetActivationFactory")]
	private static extern int RoGetActivationFactory(nint activatableClassId, ref Guid interfaceId, out nint factory);
}
