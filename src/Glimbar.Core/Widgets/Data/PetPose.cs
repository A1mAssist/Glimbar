namespace Glimbar.Core.Widgets.Data;

public enum PetEffect
{
	None,
	Heart,
	AlertMark
}

public readonly record struct PetPose(
	float X,
	bool FacingRight,
	PetClip Clip,
	int Frame,
	float FrameProgress,
	PetEffect Effect,
	float EffectProgress,
	bool Hovered);
