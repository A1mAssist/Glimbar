using Glimbar.Core.Common;

namespace Glimbar.Tests;

public sealed class BidiTextSegmenterTests
{
	[Fact]
	public void EmptyInputHasNoRunsAndWeakCharactersDoNotSelectRightToLeft()
	{
		Assert.Empty(BidiTextSegmenter.GetRuns(null));
		Assert.Empty(BidiTextSegmenter.GetRuns(""));
		Assert.False(BidiTextSegmenter.ContainsRightToLeft("abc 123 ٤٥٦ ۷۸۹ ،٪٫٬\u064E\u05B0"));
		Assert.True(BidiTextSegmenter.ContainsRightToLeft("123 אב"));
		Assert.True(BidiTextSegmenter.ContainsRightToLeft("123 ع"));
		Assert.True(BidiTextSegmenter.ContainsRightToLeft("\U00010900"));
	}

	[Fact]
	public void VisualOrderPreservesUtf16OffsetsForSupplementaryAndMalformedText()
	{
		AssertRuns("A😀אב42Z", new(0, 3, false), new(5, 2, false), new(3, 2, true), new(7, 1, false));
		AssertRuns("🙂\U00010900X  ", new(5, 2, true), new(4, 1, false), new(0, 4, true));
		AssertRuns("A\uD800א", new(0, 2, false), new(2, 1, true));
	}

	[Fact]
	public void FirstStrongRuneSetsTheBaseAndTrailingWhitespaceReturnsToIt()
	{
		AssertRuns("123 אבג", new(3, 4, true), new(0, 3, false));
		AssertRuns("A\u0301א\u05B0  ", new(0, 2, false), new(2, 2, true), new(4, 2, false));
		AssertRuns("א 12.5 ab  ", new(9, 2, true), new(7, 2, false), new(6, 1, true), new(2, 4, false), new(0, 2, true));
		AssertRuns("\u0301אב\n", new BidiRun(0, 4, true));
	}

	[Fact]
	public void NumberSeparatorsAndCurrencyFollowTheOriginalArabicContext()
	{
		AssertRuns("אב #$12.34%", new(3, 8, false), new(0, 3, true));
		AssertRuns("א12-34%", new(1, 6, false), new(0, 1, true));
		AssertRuns("ا12-34%", new(6, 1, true), new(4, 2, false), new(3, 1, true), new(1, 2, false), new(0, 1, true));
		AssertRuns("ا\u064E12-34%", new(2, 6, false), new(0, 2, true));
		AssertRuns("ا1،2", new(1, 3, false), new(0, 1, true));
		AssertRuns("a ٤:٣ x", new(0, 2, false), new(2, 3, false), new(5, 2, false));
		AssertRuns("١ ٢", new(2, 1, false), new(1, 1, true), new(0, 1, false));
	}

	private static void AssertRuns(string text, params BidiRun[] expected) =>
		Assert.Equal(expected, BidiTextSegmenter.GetRuns(text));
}
