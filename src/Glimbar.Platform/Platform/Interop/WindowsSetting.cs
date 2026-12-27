using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using Microsoft.Win32;
using WinRT;

namespace Glimbar.Platform.Interop;

internal abstract class WindowsSetting<TValue>(string settingId, int settingType, string description) where TValue : struct
{
	public enum WindowsSettingReadiness
	{
		Unusable,
		Settling,
		Ready
	}

	protected const int ToggleType = 3;
	protected const int RangeType = 4;
	protected const int ButtonType = 7;

	private static readonly Guid SettingItemInterfaceId = new("40C037CC-D8BF-489E-8697-D66BAA3221BF");
	private const int SettleTimeoutMs = 2000;
	private const int RetryDelayMs = 30000;

	// Slots in the ISettingItem interface returned by the Windows settings handler.
	private const int TypeSlot = 7;
	private const int EnabledSlot = 9;
	private const int ApplicableSlot = 10;
	private const int UpdatingSlot = 12;
	private const int GetValueSlot = 13;
	private const int SetValueSlot = 14;
	private const int InvokeSlot = 17;

	private nint _setting;
	private long _acquiredAt;
	private long _retryAt;
	private TValue? _cachedValue;
	private bool _acquisitionFailureLogged;
	private bool _unavailableLogged;
	private bool _exceptionLogged;

	protected abstract object BoxValue(TValue value);

	public TValue? GetValue() => GetValue(allowCached: true);

	// TrySetValue caches the requested value. A caller confirming a change needs a fresh Windows read.
	internal TValue? GetCurrentValue() => GetValue(allowCached: false);

	private TValue? GetValue(bool allowCached)
	{
		try
		{
			return GetReadiness() switch
			{
				WindowsSettingReadiness.Ready => _cachedValue = ReadNativeValue() ?? (allowCached ? _cachedValue : null),
				WindowsSettingReadiness.Settling when !allowCached => null,
				WindowsSettingReadiness.Settling => _cachedValue,
				_ => _cachedValue = null,
			};
		}
		catch (Exception exception) when (IsSettingError(exception))
		{
			LogExceptionOnce(exception);
			return _cachedValue = null;
		}
	}

	public unsafe bool TrySetValue(TValue value)
	{
		try
		{
			if (GetReadiness() != WindowsSettingReadiness.Ready)
			{
				return false;
			}
			using var property = new WindowsString("Value");
			nint boxedValue = MarshalInspectable<object>.FromManaged(BoxValue(value));
			try
			{
				var setValue = (delegate* unmanaged[Stdcall]<nint, nint, nint, int>)GetVtableMethod(SetValueSlot);
				int hr = setValue(_setting, property.Handle, boxedValue);
				if (hr < 0)
				{
					PlatformLog.Log($"{settingId}: Windows refused the change (0x{hr:X8})");
					return false;
				}
				_cachedValue = value;
				return true;
			}
			finally
			{
				Marshal.Release(boxedValue);
			}
		}
		catch (Exception exception) when (IsSettingError(exception))
		{
			LogExceptionOnce(exception);
			return false;
		}
	}

	protected unsafe bool TryInvokeAction(int timeoutMs)
	{
		try
		{
			long deadline = Environment.TickCount64 + timeoutMs;
			while (GetReadiness() != WindowsSettingReadiness.Ready)
			{
				if (_setting == 0 || Environment.TickCount64 >= deadline)
					return false;
				Thread.Sleep(50);
			}
			float* bounds = stackalloc float[4];
			nint actionResult = 0;
			var invoke = (delegate* unmanaged[Stdcall]<nint, nint, float*, nint*, int>)GetVtableMethod(InvokeSlot);
			int hr = invoke(_setting, 0, bounds, &actionResult);
			if (actionResult != 0)
				Marshal.Release(actionResult);
			if (hr < 0)
				PlatformLog.Log($"{settingId}: Windows refused it (0x{hr:X8})");
			return hr >= 0;
		}
		catch (Exception exception) when (IsSettingError(exception))
		{
			LogExceptionOnce(exception);
			return false;
		}
	}

	private static bool IsSettingError(Exception exception) =>
		exception is COMException or InvalidCastException or ArgumentException or OutOfMemoryException;

	private unsafe TValue? ReadNativeValue()
	{
		using var property = new WindowsString("Value");
		nint boxedValue = 0;
		var getValue = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)GetVtableMethod(GetValueSlot);
		if (getValue(_setting, property.Handle, &boxedValue) < 0 || boxedValue == 0)
			return null;
		try
		{
			return MarshalInspectable<object>.FromAbi(boxedValue) as TValue?;
		}
		finally
		{
			Marshal.Release(boxedValue);
		}
	}

	private WindowsSettingReadiness GetReadiness()
	{
		long now = Environment.TickCount64;
		if (_setting == 0)
		{
			if (now < _retryAt)
			{
				return WindowsSettingReadiness.Unusable;
			}
			_setting = AcquireSettingItem();
			_acquiredAt = now;
			if (_setting == 0)
			{
				_retryAt = now + RetryDelayMs;
				return WindowsSettingReadiness.Unusable;
			}
		}
		if (ReadNativeBool(UpdatingSlot))
		{
			return WindowsSettingReadiness.Settling;
		}
		if (ReadNativeBool(EnabledSlot) && ReadNativeBool(ApplicableSlot))
		{
			return WindowsSettingReadiness.Ready;
		}
		if (now - _acquiredAt <= SettleTimeoutMs)
		{
			return WindowsSettingReadiness.Settling;
		}
		if (!_unavailableLogged)
		{
			PlatformLog.Log($"{settingId}: Windows says this PC cannot use it (enabled {ReadNativeBool(EnabledSlot)}, applicable {ReadNativeBool(ApplicableSlot)})");
		}
		_unavailableLogged = true;
		return WindowsSettingReadiness.Unusable;
	}

	private void LogExceptionOnce(Exception exception)
	{
		if (!_exceptionLogged)
		{
			PlatformLog.Log($"{settingId}: {exception.GetType().Name} {exception.Message}");
		}
		_exceptionLogged = true;
	}

	private unsafe nint AcquireSettingItem()
	{
		try
		{
			using RegistryKey? key = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\SystemSettings\\SettingId\\" + settingId);
			string? handlerPath = key?.GetValue("DllPath") as string;
			if (handlerPath == null || !string.Equals(Path.GetDirectoryName(handlerPath), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase))
			{
				return ReportAcquisitionFailure("no handler registered" + ((handlerPath == null) ? "" : " in System32"));
			}
			if (!NativeLibrary.TryGetExport(NativeLibrary.Load(handlerPath), "GetSetting", out var address))
			{
				return ReportAcquisitionFailure("the handler has no GetSetting");
			}
			var getSetting = (delegate* unmanaged[Stdcall]<nint, nint*, uint, int>)address;
			nint instance = 0;
			using (var id = new WindowsString(settingId))
			{
				int hr = getSetting(id.Handle, &instance, 0u);
				if (hr < 0 || instance == 0)
					return ReportAcquisitionFailure($"GetSetting failed (0x{hr:X8})");
			}
			int queryResult = Marshal.QueryInterface(instance, in SettingItemInterfaceId, out var settingItem);
			Marshal.Release(instance);
			if (queryResult < 0)
				return ReportAcquisitionFailure("not the ISettingItem this build knows");

			int actualType = 0;
			var readType = (delegate* unmanaged[Stdcall]<nint, int*, int>)(*(nint**)settingItem)[TypeSlot];
			if (readType(settingItem, &actualType) < 0 || actualType != settingType)
			{
				Marshal.Release(settingItem);
				return ReportAcquisitionFailure($"not {description} (type {actualType})");
			}
			return settingItem;
		}
		catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or IOException or
			UnauthorizedAccessException or SecurityException or COMException or ArgumentException or OutOfMemoryException)
		{
			return ReportAcquisitionFailure(exception.Message);
		}
	}

	private nint ReportAcquisitionFailure(string errorMessage)
	{
		if (!_acquisitionFailureLogged)
		{
			PlatformLog.Log(settingId + ": unavailable, " + errorMessage);
		}
		_acquisitionFailureLogged = true;
		return 0;
	}

	private unsafe nint GetVtableMethod(int slotIndex)
	{
		return (*(nint**)_setting)[slotIndex];
	}

	private unsafe bool ReadNativeBool(int slotIndex)
	{
		byte booleanValue = 0;
		if (((delegate* unmanaged[Stdcall]<nint, byte*, int>)GetVtableMethod(slotIndex))(_setting, &booleanValue) >= 0)
		{
			return booleanValue != 0;
		}
		return false;
	}
}
