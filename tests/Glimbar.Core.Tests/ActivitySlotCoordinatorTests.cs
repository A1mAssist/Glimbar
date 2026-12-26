using Glimbar.Core.Activities;
using Xunit;
using static Glimbar.Core.Activities.IslandActivity;

namespace Glimbar.Core.Tests;

public sealed class ActivitySlotCoordinatorTests
{
	[Fact]
	public void SwitchingIsTemporaryButSwappingPinsAndKeepsTheCompanionStable()
	{
		var slots = new ActivitySlotCoordinator();
		slots.SetActive(IslandActivity.Media, true);
		slots.SetActive(Download, true);
		slots.SetActive(FocusTimer, true);
		Assert.False(slots.SetActive(Download, true));
		Assert.Equal([FocusTimer, Download, IslandActivity.Media], slots.Activities);
		Assert.True(slots.Switch(IslandActivity.Media));
		slots.Refresh(false);
		Assert.Equal((IslandActivity.Media, FocusTimer), (slots.Primary, slots.Companion));
		slots.SetActive(Recording, true);
		slots.Refresh(false);
		Assert.Equal((Recording, IslandActivity.Media), (slots.Primary, slots.Companion));
		Assert.True(slots.SwapCompanion());
		slots.Refresh(false);
		slots.SetActive(Export, true);
		Assert.False(slots.Refresh(false));
		Assert.Equal((IslandActivity.Media, Recording), (slots.Primary, slots.Companion));
		Assert.True(slots.Unpin(IslandActivity.Media));
		slots.Refresh(false);
		Assert.Equal((Export, Recording), (slots.Primary, slots.Companion));
	}

	[Fact]
	public void MeetingRespectsPinsAndHiddenCallsEvenAcrossSceneChanges()
	{
		var slots = new ActivitySlotCoordinator();
		slots.SetActive(Call, true);
		slots.SetActive(Download, true);
		slots.SetActive(IslandActivity.Media, true);
		slots.Refresh(false);
		Assert.Equal((IslandActivity.Media, Download), slots.Project());
		slots.PrioritizeCall = true;
		Assert.Equal((Call, IslandActivity.Media), slots.Project());
		Assert.True(slots.Pin(Download));
		Assert.Equal((Download, Call), slots.Project());
		Assert.False(slots.Switch(IslandActivity.Media));
		Assert.True(slots.Unpin(Download));
		Assert.Equal(Call, slots.Project().Primary);
		Assert.True(slots.Dismiss(Call));
		slots.PrioritizeCall = false;
		slots.PrioritizeCall = true;
		Assert.Equal((IslandActivity.Media, Download), slots.Project());
		Assert.False(slots.Pin(Call));
		Assert.True(slots.Restore(Call));
		Assert.Equal(Call, slots.Project().Primary);
		slots.PrioritizeCall = false;
		Assert.Equal((IslandActivity.Media, Download), slots.Project());
	}

	[Fact]
	public void FrozenSlotsKeepTheirRevisionWhileTheListAndSessionStateStayLive()
	{
		var slots = new ActivitySlotCoordinator();
		slots.SetActive(Call, true);
		slots.SetActive(Agent, true);
		slots.Refresh(false);
		int revision = slots.Revision;
		Assert.True(slots.DismissCurrent());
		Assert.True(slots.Pin(Call));
		slots.SetActive(Download, true);
		Assert.False(slots.Refresh(true));
		Assert.Equal(revision, slots.Revision);
		Assert.Equal((Agent, Call), (slots.Primary, slots.Companion));
		Assert.Equal((Call, Download), slots.Project());
		Assert.True(slots.SetActive(Call, false));
		Assert.True(slots.SetActive(Agent, false));
		Assert.Equal(None, slots.Pinned);
		Assert.False(slots.Restore(Agent));
		Assert.False(slots.Pin(Call));
		Assert.Equal(Download, Assert.Single(slots.Activities));
		slots.SetActive(Agent, true);
		slots.Refresh(false);
		Assert.Equal((Agent, Download), (slots.Primary, slots.Companion));
	}
}
