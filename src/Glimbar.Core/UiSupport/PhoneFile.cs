namespace Glimbar.Core.UiSupport;

public sealed record PhoneFile
{
	public string Name { get; set; }

	public long Bytes { get; set; }

	public bool IsDirectory { get; set; }

	public string? DownloadId { get; init; }

	public PhoneFile(string name, long bytes, bool isDirectory)
	{
		this.Name = name;
		this.Bytes = bytes;
		this.IsDirectory = isDirectory;

	}

	public void Deconstruct(out string name, out long bytes, out bool isDirectory)
	{
		name = Name;
		bytes = Bytes;
		isDirectory = IsDirectory;
	}
}
