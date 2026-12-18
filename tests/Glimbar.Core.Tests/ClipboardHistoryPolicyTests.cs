using System.Buffers.Binary;
using Glimbar.Core.Clipboard;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class ClipboardHistoryPolicyTests
{
	private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

	[Fact]
	public void PngSizeReadsPositiveDimensionsOnlyFromCompletePng()
	{
		byte[] valid = BuildPng(640, 480, 45);
		(int Width, int Height)? size = ClipboardPngSize.TryRead(valid);
		Assert.True(size.HasValue);
		Assert.Equal(640, size.Value.Width);
		Assert.Equal(480, size.Value.Height);

		Assert.Null(ClipboardPngSize.TryRead(BuildPng(640, 480, 44)));

		byte[] badSignature = BuildPng(640, 480, 45);
		badSignature[0] = 0;
		Assert.Null(ClipboardPngSize.TryRead(badSignature));

		byte[] missingIhdr = BuildPng(640, 480, 45);
		missingIhdr[12] = (byte)'X';
		Assert.Null(ClipboardPngSize.TryRead(missingIhdr));

		Assert.Null(ClipboardPngSize.TryRead(BuildPng(0, 480, 45)));
		Assert.Null(ClipboardPngSize.TryRead(BuildPng(640, -1, 45)));
	}

	[Fact]
	public void PngSizeRequiresEndChunkWithinLastSixtyFourBytes()
	{
		Assert.NotNull(ClipboardPngSize.TryRead(BuildPng(100, 200, 200, 136)));
		Assert.Null(ClipboardPngSize.TryRead(BuildPng(100, 200, 200, 135)));
	}

	[Fact]
	public void PreviewCollapsesWhitespaceAndCutsAtEightyCharacters()
	{
		Assert.Equal("hello world", ClipboardHistoryPolicy.BuildPreview("\r\n  hello\t  world \n"));
		string exactlyLimit = new string('a', ClipboardHistoryPolicy.PreviewLength);
		Assert.Equal(exactlyLimit, ClipboardHistoryPolicy.BuildPreview(exactlyLimit));
		Assert.Equal(exactlyLimit, ClipboardHistoryPolicy.BuildPreview(exactlyLimit + "b"));
	}

	[Fact]
	public void TextNormalizationRejectsWhitespaceAndKeepsSurrogatePairsAtLimit()
	{
		Assert.False(ClipboardHistoryPolicy.TryNormalizeText(null, out string normalized));
		Assert.Equal("", normalized);
		Assert.False(ClipboardHistoryPolicy.TryNormalizeText(" \r\n\t ", out normalized));
		Assert.True(ClipboardHistoryPolicy.TryNormalizeText("hello", out normalized));
		Assert.Equal("hello", normalized);

		string exactlyLimit = new string('a', ClipboardHistoryPolicy.MaxTextLength);
		Assert.True(ClipboardHistoryPolicy.TryNormalizeText(exactlyLimit, out normalized));
		Assert.Equal(exactlyLimit, normalized);

		string overLimit = exactlyLimit + "b";
		Assert.True(ClipboardHistoryPolicy.TryNormalizeText(overLimit, out normalized));
		Assert.Equal(exactlyLimit, normalized);

		string pairCrossingLimit = new string('a', ClipboardHistoryPolicy.MaxTextLength - 1) + "😀";
		Assert.True(ClipboardHistoryPolicy.TryNormalizeText(pairCrossingLimit, out normalized));
		Assert.Equal(new string('a', ClipboardHistoryPolicy.MaxTextLength - 1), normalized);

		string pairFittingLimit = new string('a', ClipboardHistoryPolicy.MaxTextLength - 2) + "😀";
		Assert.True(ClipboardHistoryPolicy.TryNormalizeText(pairFittingLimit, out normalized));
		Assert.Equal(pairFittingLimit, normalized);
	}

	[Fact]
	public void TrimRemovesExpiredAndOverflowUnpinnedButKeepsPinnedAndCutoffBoundary()
	{
		DateTimeOffset cutoff = Now - TimeSpan.FromHours(10);
		ClipboardHistoryPolicy.EntryState[] entries =
		[
			new(false, cutoff.AddSeconds(-1)),
			new(true, cutoff.AddDays(-5)),
			new(false, cutoff),
			new(false, Now),
			new(false, Now.AddSeconds(-1)),
			new(true, Now),
		];

		IReadOnlyList<int> removals = ClipboardHistoryPolicy.GetTrimRemovals(entries, Now, TimeSpan.FromHours(10), historySize: 2);
		Assert.Equal(new[] { 0, 4 }, removals);
	}

	[Fact]
	public void PinnedOrderIsStableAndPinToggleUsesPinnedBoundary()
	{
		ClipboardHistoryPolicy.EntryState[] entries =
		[
			new(false, Now),
			new(true, Now),
			new(false, Now),
			new(true, Now),
		];

		Assert.Equal(2, ClipboardHistoryPolicy.CountPinned(entries));
		Assert.Equal(new[] { 1, 3, 0, 2 }, ClipboardHistoryPolicy.GetPinnedFirstOrder(entries));

		ClipboardHistoryPolicy.PinToggle? pin = ClipboardHistoryPolicy.PlanPinToggle(entries, 2);
		Assert.True(pin.HasValue);
		Assert.Equal(new ClipboardHistoryPolicy.PinToggle(2, 0, true, false), pin.Value);

		ClipboardHistoryPolicy.PinToggle? unpin = ClipboardHistoryPolicy.PlanPinToggle(entries, 1);
		Assert.True(unpin.HasValue);
		Assert.Equal(new ClipboardHistoryPolicy.PinToggle(1, 1, false, true), unpin.Value);

		Assert.Null(ClipboardHistoryPolicy.PlanPinToggle(entries, -1));
		Assert.Null(ClipboardHistoryPolicy.PlanPinToggle(entries, entries.Length));
	}

	[Fact]
	public void PinToggleRejectsFiftyFirstPinButAllowsUnpinAtLimit()
	{
		List<ClipboardHistoryPolicy.EntryState> entries = new List<ClipboardHistoryPolicy.EntryState>();
		for (int index = 0; index < ClipboardHistoryPolicy.MaxPinnedEntries; index++)
		{
			entries.Add(new ClipboardHistoryPolicy.EntryState(true, Now));
		}
		entries.Add(new ClipboardHistoryPolicy.EntryState(false, Now));

		Assert.Null(ClipboardHistoryPolicy.PlanPinToggle(entries, ClipboardHistoryPolicy.MaxPinnedEntries));

		ClipboardHistoryPolicy.PinToggle? unpin = ClipboardHistoryPolicy.PlanPinToggle(entries, 0);
		Assert.True(unpin.HasValue);
		Assert.Equal(new ClipboardHistoryPolicy.PinToggle(0, ClipboardHistoryPolicy.MaxPinnedEntries - 1, false, true), unpin.Value);

		entries.RemoveAt(entries.Count - 1);
		entries.RemoveAt(0);
		entries.Add(new ClipboardHistoryPolicy.EntryState(false, Now));
		ClipboardHistoryPolicy.PinToggle? pin = ClipboardHistoryPolicy.PlanPinToggle(entries, entries.Count - 1);
		Assert.True(pin.HasValue);
		Assert.Equal(new ClipboardHistoryPolicy.PinToggle(entries.Count - 1, 0, true, false), pin.Value);
	}

	private static byte[] BuildPng(int width, int height, int length, int endChunkOffset = -1)
	{
		byte[] png = new byte[length];
		byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];
		signature.CopyTo(png, 0);
		if (length >= 16)
		{
			"IHDR"u8.CopyTo(png.AsSpan(12));
		}
		if (length >= 24)
		{
			BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), width);
			BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), height);
		}
		int offset = endChunkOffset >= 0 ? endChunkOffset : Math.Max(0, length - 8);
		if (offset + 4 <= length)
		{
			"IEND"u8.CopyTo(png.AsSpan(offset));
		}
		return png;
	}
}
