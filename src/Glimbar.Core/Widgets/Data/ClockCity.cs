namespace Glimbar.Core.Widgets.Data;

public sealed record ClockCity
{
	public string City { get; set; }

	public string ZoneId { get; set; }

	public string? Fallback { get; set; }

	public ClockCity(string city, string zoneId, string? fallback = null)
	{
		City = city;
		ZoneId = zoneId;
		Fallback = fallback;
	}

	public void Deconstruct(out string city, out string zoneId, out string? Fallback)
	{
		city = City;
		zoneId = ZoneId;
		Fallback = this.Fallback;
	}
}
