using System.Text.Json.Serialization;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	[JsonConverter(typeof(OptInConverter))]
	public bool AutoSwitchHeadphones { get; set; }
}
