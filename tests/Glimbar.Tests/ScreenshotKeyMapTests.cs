using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class ScreenshotKeyMapTests
{
	[Theory]
	[InlineData(false, false, ScreenshotKey.None)]
	[InlineData(false, true, ScreenshotKey.None)]
	[InlineData(true, false, ScreenshotKey.None)]
	[InlineData(true, true, ScreenshotKey.SnipChord)]
	public void OnlyTheSnipKeyRequiresBothModifiers(bool windowsKey, bool shift, ScreenshotKey expectedForS)
	{
		Assert.Equal(44u, ScreenshotKeyMap.PrintScreenVirtualKey);
		Assert.Equal(83u, ScreenshotKeyMap.SnipVirtualKey);
		Assert.Equal(ScreenshotKey.PrintScreen, ScreenshotKeyMap.ClassifyKey(44, ctrl: windowsKey, shift: shift));
		Assert.Equal(expectedForS, ScreenshotKeyMap.ClassifyKey('S', ctrl: windowsKey, shift: shift));
		Assert.Equal(ScreenshotKey.None, ScreenshotKeyMap.ClassifyKey('A', windowsKey, shift));
		Assert.Equal(ScreenshotKey.None, ScreenshotKeyMap.ClassifyKey(0x10053, windowsKey, shift));
	}

	[Fact]
	public void ReplayPressesOnlyMissingModifiersAndReleasesThemInReverseOrder()
	{
		ushort[] held = [16, 17, 18, 91];
		var checkedKeys = new List<ushort>();
		var strokes = ScreenshotKeyMap.BuildSyntheticStrokes(triggerKey: 'S', heldKeys: held, isKeyDown: key =>
		{
			checkedKeys.Add(key);
			return key == 17;
		});

		Assert.Equal(held, checkedKeys);
		KeyStroke[] expected =
		[
			new(16, false), new(18, false), new(91, false),
			new('S', false), new('S', true),
			new(91, true), new(18, true), new(16, true)
		];
		Assert.Equal(expected, strokes);
	}

	[Fact]
	public void TriggerAloneIsAReadOnlyPressAndReleaseEvenWhenAllModifiersAreStillDown()
	{
		KeyStroke[] expected = [new(44, false), new(44, true)];
		var alone = ScreenshotKeyMap.BuildSyntheticStrokes(44, [], _ => throw new InvalidOperationException());
		var stillHeld = ScreenshotKeyMap.BuildSyntheticStrokes(44, [16, 91], _ => true);

		Assert.Equal(expected, alone);
		Assert.Equal(expected, stillHeld);
		var list = Assert.IsAssignableFrom<IList<KeyStroke>>(alone);
		Assert.Throws<NotSupportedException>(() => list[0] = default);
	}

	[Fact]
	public void ReplayKeepsRepeatedKeysAndChecksEachOccurrenceOnce()
	{
		int checks = 0;
		var strokes = ScreenshotKeyMap.BuildSyntheticStrokes(44, [91, 16, 91], _ => ++checks == 2);

		Assert.Equal(3, checks);
		KeyStroke[] expected = [new(91, false), new(91, false), new(44, false), new(44, true), new(91, true), new(91, true)];
		Assert.Equal(expected, strokes);
	}
}
