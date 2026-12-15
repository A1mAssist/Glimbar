using Glimbar.Core.Formatting;

namespace Glimbar.Core.UiSupport;

public static class GraphicsAdapterPolicy
{
	private const uint Nvidia = 0x10DE;

	public static bool PrefersSoftwareByDefault(uint vendorId, uint deviceId, string? adapterName) =>
		vendorId == Nvidia && (deviceId is >= 0x2B00 and <= 0x2FFF ||
			(adapterName is not null && BlackwellGpuRegex.GetRegex().IsMatch(adapterName)));

	public static bool ShouldUseSoftware(bool forceSoftware, bool forceHardware, bool prefersSoftware) =>
		forceSoftware || (prefersSoftware && !forceHardware);
}
