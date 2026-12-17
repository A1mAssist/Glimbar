namespace Glimbar.Platform.Interop;

internal sealed record TrayMenuItem
{
	public int Id { get; set; }

	public string Text { get; set; }

	public bool Checked { get; set; }

	public bool IsCheckable { get; }

	public bool Enabled { get; set; }

	public string Shortcut { get; set; }

	public bool HasSubmenu { get; set; }

	public static readonly TrayMenuItem Separator = new TrayMenuItem(0, "");

	public TrayMenuItem(int id, string text, bool? @checked = null, bool enabled = true, string? shortcut = null, bool hasSubmenu = false)
	{
		this.Id = id;
		this.Text = text;
		this.Checked = @checked ?? false;
		this.IsCheckable = @checked.HasValue;
		this.Enabled = enabled;
		this.Shortcut = shortcut ?? "";
		this.HasSubmenu = hasSubmenu;
	}

	public bool IsSeparator => Text.Length == 0;

	public void Deconstruct(out int id, out string text, out bool isChecked, out bool enabled)
	{
		id = Id;
		text = Text;
		isChecked = Checked;
		enabled = Enabled;
	}
}
