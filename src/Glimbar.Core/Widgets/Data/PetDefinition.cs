using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public sealed record PetDefinition(
	PetKind Kind,
	string Key,
	string DisplayName,
	IReadOnlyDictionary<PetClip, PetAnimationClip> Clips,
	float WalkSpeed = 0.128f,
	float MinIdleWidth = 172f)
{
	public PetAnimationClip GetClip(PetClip clip) => Clips[clip];
}
