using System;

namespace Glimbar.Core.Formatting;

public sealed record AppTimeEntry
{
	public string App { get; set; }

	public TimeSpan Time { get; set; }

	public bool Game { get; set; }

	public AppTimeEntry(string app, TimeSpan time, bool game)
	{
		this.App = app;
		this.Time = time;
		this.Game = game;

	}

	public void Deconstruct(out string app, out TimeSpan time, out bool game)
	{
		app = App;
		time = Time;
		game = Game;
	}
}
