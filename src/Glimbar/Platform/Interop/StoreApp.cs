namespace Glimbar.Platform.Interop;

internal sealed record StoreApp
{
	public string Name { get; set; }

	public string FullName { get; set; }

	public StoreApp(string name, string fullName)
	{
		this.Name = name;
		this.FullName = fullName;
	}

	public void Deconstruct(out string name, out string fullName)
	{
		name = Name;
		fullName = FullName;
	}
}
