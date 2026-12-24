using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TrayIconLiveUpdateTests
{
	private const uint IconFlag = 0x2u;
	private const uint TipFlag = 0x4u;

	[Theory]
	[InlineData(0u, IconFlag, true)]
	[InlineData(1u, IconFlag | TipFlag, true)]
	[InlineData(1u, TipFlag, false)]
	[InlineData(1u, 0u, false)]
	[InlineData(2u, IconFlag, false)]
	[InlineData(3u, IconFlag, false)]
	[InlineData(4u, IconFlag, false)]
	public void OnlyIconBearingAddOrModifyPromotesRestoredItem(uint message, uint flags, bool expected)
	{
		Assert.Equal(expected, TaskbarShellHost.IsLiveTrayIconUpdate(message, flags));
	}
}
