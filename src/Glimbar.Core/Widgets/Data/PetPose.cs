namespace Glimbar.Core.Widgets.Data;

public enum PetEffect
{
	None,
	Heart,
	AlertMark,
	Device,
	Completed
}

public readonly record struct PetPose(
	float X,
	bool FacingRight,
	PetClip Clip,
	int Frame,
	float FrameProgress,
	PetEffect Effect,
	float EffectProgress,
	bool Hovered)
{
	// Only the hover sparkle interpolates within a sprite frame.
	public PetPose VisualKey() => Hovered ? this : this with { FrameProgress = 0f };
}
