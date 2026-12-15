using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckStatus(int? Cpu, int? Gpu, int? Ram, int? Temp, double Volume, bool Muted, bool MicMuted, bool InputBlocked, DeckMedia? Media, int? CpuTemp = null, int? GpuTemp = null, bool Recording = false, double RecordingSeconds = 0.0, bool Locked = false)
{
	public int? Cpu { get; set; } = Cpu;

	public int? Gpu { get; set; } = Gpu;

	public int? Ram { get; set; } = Ram;

	public int? Temp { get; set; } = Temp;

	public double Volume { get; set; } = Volume;

	public bool Muted { get; set; } = Muted;

	public bool MicMuted { get; set; } = MicMuted;

	public bool InputBlocked { get; set; } = InputBlocked;

	public DeckMedia? Media { get; set; } = Media;

	public int? CpuTemp { get; set; } = CpuTemp;

	public int? GpuTemp { get; set; } = GpuTemp;

	public bool Recording { get; set; } = Recording;

	public double RecordingSeconds { get; set; } = RecordingSeconds;

	public bool Locked { get; set; } = Locked;

	public static readonly DeckStatus Empty = new DeckStatus(null, null, null, null, 0.0, Muted: false, MicMuted: false, InputBlocked: false, null);

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckStatus");
		stringBuilder.Append(" { ");
		if (PrintMembers(stringBuilder))
		{
			stringBuilder.Append(' ');
		}
		stringBuilder.Append('}');
		return stringBuilder.ToString();
	}

	private bool PrintMembers(StringBuilder builder)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		builder.Append("Cpu = ");
		builder.Append(Cpu.ToString());
		builder.Append(", Gpu = ");
		builder.Append(Gpu.ToString());
		builder.Append(", Ram = ");
		builder.Append(Ram.ToString());
		builder.Append(", Temp = ");
		builder.Append(Temp.ToString());
		builder.Append(", Volume = ");
		builder.Append(Volume.ToString());
		builder.Append(", Muted = ");
		builder.Append(Muted.ToString());
		builder.Append(", MicMuted = ");
		builder.Append(MicMuted.ToString());
		builder.Append(", InputBlocked = ");
		builder.Append(InputBlocked.ToString());
		builder.Append(", Media = ");
		builder.Append(Media);
		builder.Append(", CpuTemp = ");
		builder.Append(CpuTemp.ToString());
		builder.Append(", GpuTemp = ");
		builder.Append(GpuTemp.ToString());
		builder.Append(", Recording = ");
		builder.Append(Recording.ToString());
		builder.Append(", RecordingSeconds = ");
		builder.Append(RecordingSeconds.ToString());
		builder.Append(", Locked = ");
		builder.Append(Locked.ToString());
		return true;
	}
}
