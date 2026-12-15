namespace Glimbar.App;

public sealed record TaskbarPin
{
	public string Path { get; set; }

	public string Name { get; set; }

	public string Key { get; set; }

	public TaskbarPin(string path, string name, string key = "")
	{
		Path = path;
		Name = name;
		Key = key;
	}

	public void Deconstruct(out string path, out string name, out string key)
	{
		path = Path;
		name = Name;
		key = Key;
	}
}
