using Windows.Foundation;

namespace Glimbar.Platform.Interop;

internal sealed class WindowsRangeSetting : WindowsSetting<uint>
{
	public WindowsRangeSetting(string settingId)
		: base(settingId, RangeType, "a range setting")
	{
	}

	protected override object BoxValue(uint value)
	{
		return PropertyValue.CreateUInt32(value);
	}
}
