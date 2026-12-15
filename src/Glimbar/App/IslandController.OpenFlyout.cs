using System.Collections.Generic;
using Glimbar.Configuration;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record OpenFlyout
	{
		public TaskbarOverlayController Bar { get; set; }
		public IconFlyoutKind Kind { get; set; }
		public IReadOnlyList<FlyoutSource> Shown { get; set; }

		public OpenFlyout(TaskbarOverlayController bar, IconFlyoutKind kind, IReadOnlyList<FlyoutSource> shown)
		{
			Bar = bar;
			Kind = kind;
			Shown = shown;
		}

		public void Deconstruct(out TaskbarOverlayController bar, out IconFlyoutKind kind,
			out IReadOnlyList<FlyoutSource> shown)
		{
			bar = Bar;
			kind = Kind;
			shown = Shown;
		}
	}
}
