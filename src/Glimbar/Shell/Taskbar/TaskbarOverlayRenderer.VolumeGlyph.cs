namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	internal bool VolumeGlyphAnimating => _volumeGlyph.IsAnimating;

	internal void SetVolumeGlyphTarget(float level, bool muted)
	{
		_volumeTargetLevel = level;
		_volumeTargetMuted = muted;
	}

	internal bool AdvanceVolumeGlyphAnimation(float deltaSeconds)
	{
		float silentBefore = _volumeGlyph.SilentAmount;
		float highBefore = _volumeGlyph.HighAmount;
		bool animatingBefore = _volumeGlyph.IsAnimating;
		_volumeGlyph.Advance(deltaSeconds, _volumeTargetLevel, _volumeTargetMuted, ReduceMotion);
		return silentBefore != _volumeGlyph.SilentAmount || highBefore != _volumeGlyph.HighAmount ||
			animatingBefore != _volumeGlyph.IsAnimating;
	}
}
