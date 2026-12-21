using System;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Windows;

internal sealed class DisplayPowerMonitor : IDisposable
{
	private static readonly Guid ConsoleDisplayStateGuid = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
	private const uint DeviceNotifyCallback = 2u;
	private const uint PbtPowerSettingChange = 0x8013u;

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate uint DeviceNotifyCallbackRoutine(nint context, uint type, nint setting);

	[StructLayout(LayoutKind.Sequential)]
	private struct SubscribeParameters
	{
		public nint Callback;
		public nint Context;
	}

	private DeviceNotifyCallbackRoutine? _callback;
	private nint _subscribeParameters;
	private nint _registration;
	private bool _disposed;
	private volatile bool _displayOff;

	public bool IsDisplayOff => _displayOff;

	public DisplayPowerMonitor()
	{
		try
		{
			DeviceNotifyCallbackRoutine callback = OnPowerNotification;
			_callback = callback;
			var parameters = new SubscribeParameters
			{
				Callback = Marshal.GetFunctionPointerForDelegate(callback),
				Context = 0
			};
			_subscribeParameters = Marshal.AllocHGlobal(Marshal.SizeOf<SubscribeParameters>());
			Marshal.StructureToPtr(parameters, _subscribeParameters, false);
			Guid setting = ConsoleDisplayStateGuid;
			if (PowerSettingRegisterNotification(ref setting, DeviceNotifyCallback, _subscribeParameters, out _registration) != 0)
			{
				Marshal.FreeHGlobal(_subscribeParameters);
				_subscribeParameters = 0;
				_registration = 0;
				_callback = null;
			}
		}
		catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
		{
			_registration = 0;
			if (_subscribeParameters != 0)
			{
				Marshal.FreeHGlobal(_subscribeParameters);
				_subscribeParameters = 0;
			}
			_callback = null;
			PlatformLog.Log("Display power notification unavailable: " + exception.Message);
		}
	}

	private uint OnPowerNotification(nint context, uint type, nint setting)
	{
		if (type == PbtPowerSettingChange && setting != 0)
		{
			Guid powerSetting = Marshal.PtrToStructure<Guid>(setting);
			if (powerSetting == ConsoleDisplayStateGuid)
			{
				uint dataLength = (uint)Marshal.ReadInt32(setting, 16);
				if (dataLength >= 4)
					_displayOff = Marshal.ReadInt32(setting, 20) == 0;
			}
		}
		return 0u;
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		if (_registration != 0)
		{
			PowerSettingUnregisterNotification(_registration);
			_registration = 0;
		}
		if (_subscribeParameters != 0)
		{
			Marshal.FreeHGlobal(_subscribeParameters);
			_subscribeParameters = 0;
		}
		GC.KeepAlive(_callback);
		_callback = null;
	}

	[DllImport("powrprof.dll", EntryPoint = "PowerSettingRegisterNotification", SetLastError = true)]
	private static extern uint PowerSettingRegisterNotification(ref Guid settingGuid, uint flags, nint recipient, out nint registrationHandle);

	[DllImport("powrprof.dll", EntryPoint = "PowerSettingUnregisterNotification", SetLastError = true)]
	private static extern uint PowerSettingUnregisterNotification(nint registrationHandle);
}
