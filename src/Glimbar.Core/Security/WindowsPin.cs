namespace Glimbar.Core.Security;

public sealed record WindowsPin
{
	public string Name { get; set; }

	public bool IsPackaged { get; set; }

	public WindowsPin(string name, bool isPackaged)
	{
		this.Name = name;
		this.IsPackaged = isPackaged;

	}

	public void Deconstruct(out string name, out bool isPackaged)
	{
		name = Name;
		isPackaged = IsPackaged;
	}
}
