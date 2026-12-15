using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class NoticeGroupTests
{
	private static NoticeEntry Entry(string app, string title = "News") =>
		new(new NotificationItem(1, app, "", title, "", null), DateTimeOffset.UnixEpoch, null);

	[Fact]
	public void InterleavedGroupsKeepTheirSourceIndicesAndFirstAppearanceOrder()
	{
		var rows = NoticeRowBuilder.Build(["Mail", "Chat", "Mail", "mail", "Chat"],
			new Dictionary<string, int> { ["Chat"] = -1 }, new HashSet<string> { "Mail", "mail" });

		Assert.Equal(new NoticeRow[]
		{
			new(0, 2, 0, "Mail", true),
			new(0, 0, 0, "Mail", false),
			new(2, 0, 0, "Mail", false),
			new(4, 1, 1, "Chat", false),
			new(3, 0, 0, "mail", false)
		}, rows);
		Assert.Empty(NoticeRowBuilder.Build([]));
	}

	[Theory]
	[InlineData(2, 1, 3, 0)]
	[InlineData(0, -1, 3, 2)]
	[InlineData(0, -7, 3, 2)]
	[InlineData(4, 0, 3, 1)]
	[InlineData(3, -1, 1, 0)]
	[InlineData(0, 1, 0, 0)]
	[InlineData(int.MaxValue, 1, 3, 2)]
	public void StackPositionWrapsInBothDirections(int start, int delta, int count, int expected) =>
		Assert.Equal(expected, NoticeRowBuilder.WrapPosition(start, delta, count));

	[Fact]
	public void ANewInstanceResetsOnlyTheAffectedStackEvenWhenTheContentsAreEqual()
	{
		var groups = new NoticeGroupState();
		var mail = Entry("Mail");
		var chat = Entry("Chat");
		var previous = groups.Update([mail, chat, Entry("Mail"), Entry("Chat")]);
		Assert.True(groups.Move(mail, -1));
		Assert.True(groups.Move(chat, 1));
		groups.Expand(chat);
		groups.Update(previous);
		Assert.Equal(1, groups.Positions["Mail"]);

		groups.Update([mail with { }, .. previous]);
		Assert.DoesNotContain("Mail", groups.Positions.Keys);
		Assert.Equal(1, groups.Positions["Chat"]);
		Assert.Contains("Chat", groups.Expanded);
		groups.Update([mail]);
		Assert.Empty(groups.Positions);
		Assert.Empty(groups.Expanded);
		Assert.False(groups.Move(mail, 1));
	}

	[Fact]
	public void MissingApplicationNameUsesTitleAndCollapseKeepsTheStackPosition()
	{
		var groups = new NoticeGroupState();
		var entry = Entry("");
		groups.Update([entry, Entry("", "News"), Entry("", "Weather")]);
		groups.Move(entry, 1);
		groups.Expand(entry);
		Assert.Contains("News", groups.Expanded);
		groups.Collapse(entry);
		Assert.Empty(groups.Expanded);
		Assert.Equal(1, groups.Positions["News"]);
	}

	[Fact]
	public void QueueChangesDoNotMoveTheHitsOfAnAlreadyDrawnFrame()
	{
		var queue = new NoticeQueue();
		var groups = new NoticeGroupState();
		queue.Enqueue(Entry("Mail").Item);
		queue.Enqueue(Entry("Mail").Item);
		var frame = groups.Update(queue.Snapshot);
		queue.Clear();
		Assert.Same(frame[0], groups.At(0));
		Assert.Null(groups.At(-1));
		Assert.Null(groups.At(2));
		Assert.True(groups.Move(frame[0], 1));
		groups.Update(queue.Snapshot);
		Assert.Null(groups.At(0));
	}

	[Fact]
	public void PartialWheelStepsCarryOverAndCancelWhenDirectionChanges()
	{
		var groups = new NoticeGroupState();
		Assert.Equal(0, groups.ConsumeWheelDelta(90));
		Assert.Equal(0, groups.ConsumeWheelDelta(-30));
		Assert.Equal(2, groups.ConsumeWheelDelta(190));
		Assert.Equal(-1, groups.ConsumeWheelDelta(-130));
	}
}
