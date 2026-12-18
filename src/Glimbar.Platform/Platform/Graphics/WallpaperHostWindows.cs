using System.Collections.Generic;
using System.Threading;
using Glimbar.Core.Common;

namespace Glimbar.Platform.Graphics;

internal sealed record WallpaperHostWindows
{
	public delegate bool WallpaperFrameRenderCallback(ScreenRect screen, int width, int height, nint destination, int stride);

	public IReadOnlyList<ScreenRect> Screens { get; set; }

	public WallpaperFrameRenderCallback Copy { get; set; }

	private static WallpaperHostWindows? _instance;

	public static WallpaperHostWindows? Current
	{
		get
		{
			return Volatile.Read(in _instance);
		}
		set
		{
			Volatile.Write(ref _instance, value);
		}
	}

	public WallpaperHostWindows(IReadOnlyList<ScreenRect> screens, WallpaperFrameRenderCallback copy)
	{
		this.Screens = screens;
		this.Copy = copy;
	}

	public void Deconstruct(out IReadOnlyList<ScreenRect> screens, out WallpaperFrameRenderCallback copy)
	{
		screens = Screens;
		copy = Copy;
	}
}
