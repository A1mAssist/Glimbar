using Glimbar.Core.Diagnostics;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class GraphicsPolicyTests
{
	[Fact]
	public void StallUsesSecondsAndDefersRestartUntilLeavingFullscreen()
	{
		var policy = new StallRescuePolicy(0);
		Assert.Equal(RescueStep.Wait, policy.NextStep(100, false, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(119.99, false, false));
		Assert.Equal(RescueStep.Processor, policy.NextStep(120, false, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(121, false, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(160, true, true));
		Assert.Equal(RescueStep.Restart, policy.NextStep(160, true, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(161, true, false));
		policy.ClearStall();
		Assert.Equal(0, policy.ElapsedSeconds(180));
		Assert.Equal(RescueStep.Wait, policy.NextStep(180, false, false));
		Assert.Equal(RescueStep.Processor, policy.NextStep(200, false, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(240, true, false));
	}

	[Fact]
	public void DoesNotRestartAgainAfterTwoRescueAttempts()
	{
		var policy = new StallRescuePolicy(2);
		Assert.Equal(RescueStep.Wait, policy.NextStep(0, true, false));
		Assert.Equal(RescueStep.Wait, policy.NextStep(60, true, false));
	}

	[Theory]
	[InlineData(0x10DE, 0x2AFF, null, false)]
	[InlineData(0x10DE, 0x2B00, null, true)]
	[InlineData(0x10DE, 0x2FFF, null, true)]
	[InlineData(0x10DE, 0x3000, null, false)]
	[InlineData(0x10DE, 0, "NVIDIA GeForce RTX 5090", true)]
	[InlineData(0x10DE, 0, "RTX PRO Blackwell", true)]
	[InlineData(0x10DE, 0, "NVIDIA GeForce RTX 4090", false)]
	[InlineData(0x1002, 0x2B00, "Blackwell", false)]
	public void DefaultAdapterChoiceRespectsVendorDeviceAndName(int vendor, int device, string? name, bool software) =>
		Assert.Equal(software, GraphicsAdapterPolicy.PrefersSoftwareByDefault((uint)vendor, (uint)device, name));

	[Theory]
	[InlineData(false, false, true, true)]
	[InlineData(false, false, false, false)]
	[InlineData(false, true, true, false)]
	[InlineData(true, true, false, true)]
	public void ExplicitSoftwareWinsWhenBothOverridesAreSet(bool software, bool hardware, bool prefersSoftware, bool expected) =>
		Assert.Equal(expected, GraphicsAdapterPolicy.ShouldUseSoftware(software, hardware, prefersSoftware));
}
