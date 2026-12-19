using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed record TaskbarExtras
{
	public bool HasMusic { get; set; }

	public bool Playing { get; set; }

	public SKImage? Artwork { get; set; }

	public string? Timer { get; set; }
	public bool TimerPaused { get; set; }

	public static readonly TaskbarExtras Empty = new TaskbarExtras(false, false, null, null);

	public TaskbarExtras(bool hasMusic, bool playing, SKImage? artwork, string? timer, bool timerPaused = false)
	{
		this.HasMusic = hasMusic;
		this.Playing = playing;
		this.Artwork = artwork;
		this.Timer = timer;
		this.TimerPaused = timerPaused;
	}

	public void Deconstruct(out bool hasMusic, out bool playing, out SKImage? artwork, out string? timer)
	{
		hasMusic = HasMusic;
		playing = Playing;
		artwork = Artwork;
		timer = Timer;
	}
}
