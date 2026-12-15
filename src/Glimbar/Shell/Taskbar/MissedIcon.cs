using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal sealed record MissedIcon
{
	public TrayRecord Record { get; set; }

	public nint Window { get; set; }

	public MissedIcon(TrayRecord record, nint window)
	{
		this.Record = record;
		this.Window = window;
	}

	public void Deconstruct(out TrayRecord record, out nint window)
	{
		record = Record;
		window = Window;
	}
}
