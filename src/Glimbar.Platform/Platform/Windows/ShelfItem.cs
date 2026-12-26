namespace Glimbar.Platform.Windows;

public sealed record ShelfItem
{
	public string Path { get; set; }

	public string Name { get; set; }

	public string Extension { get; set; }

	public bool IsDirectory { get; set; }
	public bool IsPinned { get; init; }
	public bool IsMissing { get; init; }

	public ShelfItem(string path, string name, string extension, bool isDirectory)
	{
		this.Path = path;
		this.Name = name;
		this.Extension = extension;
		this.IsDirectory = isDirectory;
	}

	public void Deconstruct(out string path, out string name, out string extension, out bool isDirectory)
	{
		path = Path;
		name = Name;
		extension = Extension;
		isDirectory = IsDirectory;
	}
}
