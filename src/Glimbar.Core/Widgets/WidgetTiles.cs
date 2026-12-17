using System;

namespace Glimbar.Core.Widgets;

[Flags]
public enum WidgetTiles
{
	None = 0,
	Date = 1,
	Timer = 2,
	Weather = 4,
	Stats = 8,
	Clock = 0x10,
	Todo = 0x20,
	Photos = 0x40,
	Battery = 0x80,
	DayClock = 0x100,
	Note = 0x200,
	Countdown = 0x400,
	Calculator = 0x800,
	Currency = 0x1000,
	Website = 0x2000,
	Ping = 0x4000,
	PlayTime = 0x8000,
	ScreenTime = 0x10000,
	Air = 0x20000,
	Sun = 0x40000,
	Progress = 0x80000,
	AnalogClock = 0x100000,
	PlainWeather = 0x200000,
	MusicCover = 0x400000,
	MusicRecord = 0x800000,
	Text = 0x1000000,
	Proxy = 0x2000000,
	All = Date | Timer | Weather | Stats
}
