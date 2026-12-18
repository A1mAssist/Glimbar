namespace Glimbar.Services.Integrations;

public sealed record AudioOutput
{
	public string Id { get; set; }

	public string Name { get; set; }

	public bool IsDefault { get; set; }

	public string Full { get; set; }

	public AudioOutput(string id, string name, bool isDefault, string full = "")
	{
		this.Id = id;
		this.Name = name;
		this.IsDefault = isDefault;
		this.Full = full;
	}

	public void Deconstruct(out string id, out string name, out bool isDefault, out string full)
	{
		id = Id;
		name = Name;
		isDefault = IsDefault;
		full = Full;
	}
}
