using System.Linq;

namespace Glimbar.Rendering;

public sealed record WeatherPlace
{
	public string Name { get; set; }

	public string Region { get; set; }

	public string Country { get; set; }

	public double Latitude { get; set; }

	public double Longitude { get; set; }

	public WeatherPlace(string name, string region, string country, double latitude, double longitude)
	{
		this.Name = name;
		this.Region = region;
		this.Country = country;
		this.Latitude = latitude;
		this.Longitude = longitude;
	}

	public string Label => string.Join(", ", new string[3]
		{
			Name,
			Region,
			Country
		}.Where((string text) => text.Length > 0).Distinct());

	public void Deconstruct(
		out string name,
		out string region,
		out string country,
		out double latitude,
		out double longitude)
	{
		name = Name;
		region = Region;
		country = Country;
		latitude = Latitude;
		longitude = Longitude;
	}
}
