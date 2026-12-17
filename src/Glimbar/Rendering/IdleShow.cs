using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering;

public record struct IdleShow(
	IdleFaceKind Face,
	PetKind Pet,
	PetPose Pose,
	string PetName = "",
	string PetColor = "classic");
