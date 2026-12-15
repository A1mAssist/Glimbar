using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record PreviewTarget
	{
		public string Key { get; set; }
		public TaskbarOverlayController Bar { get; set; }
		public string AppKey { get; set; }
		public PreviewAnchor Anchor { get; set; }

		public PreviewTarget(string key, TaskbarOverlayController bar, string appKey, PreviewAnchor anchor)
		{
			Key = key;
			Bar = bar;
			AppKey = appKey;
			Anchor = anchor;
		}

		public void Deconstruct(out string key, out TaskbarOverlayController bar, out string appKey,
			out PreviewAnchor anchor)
		{
			key = Key;
			bar = Bar;
			appKey = AppKey;
			anchor = Anchor;
		}
	}
}
