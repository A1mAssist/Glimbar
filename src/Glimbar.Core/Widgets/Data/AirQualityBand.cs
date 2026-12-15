namespace Glimbar.Core.Widgets.Data;

public static class AirQualityBand
{
	public static AirBand Classify(int aqi) => aqi switch
	{
		<= 50 => AirBand.Good,
		<= 100 => AirBand.Moderate,
		<= 150 => AirBand.SensitiveGroups,
		<= 200 => AirBand.Unhealthy,
		<= 300 => AirBand.VeryUnhealthy,
		_ => AirBand.Hazardous
	};
}
