using System.Collections.Generic;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record ExpectedWindow
	{
		public string AppKey { get; set; }
		public nint Monitor { get; set; }
		public HashSet<nint> Known { get; set; }
		public double Until { get; set; }

		public ExpectedWindow(string appKey, nint monitor, HashSet<nint> known, double until)
		{
			AppKey = appKey;
			Monitor = monitor;
			Known = known;
			Until = until;
		}

		public void Deconstruct(out string appKey, out nint monitor, out HashSet<nint> known, out double until)
		{
			appKey = AppKey;
			monitor = Monitor;
			known = Known;
			until = Until;
		}
	}
}
