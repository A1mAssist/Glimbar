using System;

namespace Glimbar.Core.UiSupport;

public static class GpuCounterCatalog
{
	public static readonly Guid DxgiProviderId = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

	public static readonly Guid D3D9ProviderId = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");

	public const ushort DxgiEngineCounterId = 42;

	public const ushort D3D9EngineCounterId = 1;

	public static readonly Guid KernelProviderId = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");

	public const ushort KernelMemoryCounterId = 184;

	public const ulong KernelProviderKeyword = 134217728uL;

	public static bool IsEngineCounter(Guid adapterId, ushort counterId)
	{
		if (counterId != 42 || !(adapterId == DxgiProviderId))
		{
			if (counterId == 1)
			{
				return adapterId == D3D9ProviderId;
			}
			return false;
		}
		return true;
	}

	public static bool IsMemoryCounter(Guid adapterId, ushort counterId)
	{
		if (counterId == 184)
		{
			return adapterId == KernelProviderId;
		}
		return false;
	}
}
