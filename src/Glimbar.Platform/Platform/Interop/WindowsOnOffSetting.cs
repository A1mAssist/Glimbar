using Windows.Foundation;

namespace Glimbar.Platform.Interop;

internal sealed class WindowsOnOffSetting : WindowsSetting<bool>
{
	public WindowsOnOffSetting(string settingId)
		: base(settingId, ToggleType, "an on/off setting")
	{
	}

	protected override object BoxValue(bool value)
	{
		return PropertyValue.CreateBoolean(value);
	}
}
