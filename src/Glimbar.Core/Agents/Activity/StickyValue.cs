namespace Glimbar.Core.Agents.Activity;

public sealed class StickyValue
{
	public const double HoldSeconds = 3.0;

	private float? _value;

	private double _updatedAt;

	public float? Update(float? value, bool valid, double nowSeconds)
	{
		if (!valid)
		{
			_value = null;
			return null;
		}
		if (value.HasValue)
		{
			_value = value;
			_updatedAt = nowSeconds;
		}
		else if (nowSeconds - _updatedAt > 3.0)
		{
			_value = null;
		}
		return _value;
	}
}
