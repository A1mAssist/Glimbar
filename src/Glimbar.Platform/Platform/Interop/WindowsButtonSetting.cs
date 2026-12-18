using System;

namespace Glimbar.Platform.Interop;

internal sealed class WindowsButtonSetting : WindowsSetting<bool>
{
	public WindowsButtonSetting(string settingId)
		: base(settingId, ButtonType, "a button")
	{
	}

	protected override object BoxValue(bool value)
	{
		throw new NotSupportedException();
	}

	public bool TryPress(int timeoutMs)
	{
		return base.TryInvokeAction(timeoutMs);
	}
}
