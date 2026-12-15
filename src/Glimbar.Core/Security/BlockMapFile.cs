using System.Collections.Generic;

namespace Glimbar.Core.Security;

public sealed record BlockMapFile
{
	public string Name { get; set; }

	public long Size { get; set; }

	public IReadOnlyList<byte[]> Blocks { get; set; }

	public BlockMapFile(string name, long size, IReadOnlyList<byte[]> blocks)
	{
		this.Name = name;
		this.Size = size;
		this.Blocks = blocks;

	}

	public void Deconstruct(out string name, out long size, out IReadOnlyList<byte[]> blocks)
	{
		name = Name;
		size = Size;
		blocks = Blocks;
	}
}
