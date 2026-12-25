using System;

namespace Glimbar.Core.Taskbar.Model;

public sealed record TrayRecord
{
	public string Program { get; set; }

	public Guid Id { get; set; }

	public uint Number { get; set; }

	public string Tip { get; set; }

	public byte[]? Picture { get; set; }

	public TrayRecord(string program, Guid id, uint number, string tip, byte[]? picture)
	{
		this.Program = program;
		this.Id = id;
		this.Number = number;
		this.Tip = tip;
		this.Picture = picture;

	}

	public string Key => TaskbarAppKeyParser.BuildTrayIconKey(Program, Id, Number);

	public string ProcessName
	{
		get
		{
			ReadOnlySpan<char> fileName = Program.AsSpan(Program.AsSpan().LastIndexOfAny('\\', '/') + 1);
			if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
			{
				return fileName.ToString();
			}
			return fileName[..^4].ToString();
		}
	}

	public void Deconstruct(out string program, out Guid id, out uint number, out string tip, out byte[]? picture)
	{
		program = Program;
		id = Id;
		number = Number;
		tip = Tip;
		picture = Picture;
	}
}
