namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public void ReloadFonts()
	{
		_painters.ResetCaches(false);
		_textResources.Reset();
		_measuredTrackTitle = "";
		_measuredTrackWidth = 0;
		_textLayout.ClearCaches();
		DisposeMediaFonts();
		ResetTileCaches(false);
		_textResources.Load(_metrics);
	}

	private void DisposeMediaFonts()
	{
		_mediaTitleFont?.Dispose();
		_mediaCaptionFont?.Dispose();
		_mediaTitleFont = _mediaCaptionFont = null;
	}
}
