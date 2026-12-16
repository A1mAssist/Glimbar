namespace Glimbar.Core.Taskbar.Model;

public sealed record StartFolderShortcut
{
	public string Name { get; set; }

	public string Path { get; set; }

	public string Program { get; set; }

	public bool HasArguments { get; set; }

	public string Folder { get; set; } = "";

	public string FolderDisplayName { get; set; } = "";

	public StartFolderShortcut(string name, string path, string program, bool asks, string folder = "", string folderDisplayName = "")
	{
		this.Name = name;
		this.Path = path;
		this.Program = program;
		this.HasArguments = asks;
		this.Folder = folder;
		this.FolderDisplayName = folderDisplayName;

	}

	public void Deconstruct(out string name, out string path, out string program, out bool hasArguments)
	{
		name = Name;
		path = Path;
		program = Program;
		hasArguments = HasArguments;
	}
}
