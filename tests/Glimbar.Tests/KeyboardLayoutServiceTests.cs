using Glimbar.Platform.Interop;

namespace Glimbar.Tests;

public sealed class KeyboardLayoutServiceTests
{
	[Theory]
	[InlineData(-1, false)]
	[InlineData(0, false)]
	[InlineData(1, true)]
	[InlineData(2, true)]
	public void ASingleLoadedKeyboardLayoutIsStillAUsableLayout(int count, bool expected)
	{
		Assert.Equal(expected, KeyboardLayoutService.HasLoadedLayouts(count));
	}

	[Theory]
	[InlineData("Microsoft Pinyin", true)]
	[InlineData("微软拼音", true)]
	[InlineData("Microsoft Pinyin IME", true)]
	[InlineData("Pinyin - Simplified Chinese", false)]
	[InlineData("Microsoft Bopomofo", false)]
	[InlineData("US Keyboard", false)]
	[InlineData(null, false)]
	[InlineData("", false)]
	public void PinyinMarkerOnlyMatchesPinyinImeDescriptions(string? description, bool expected)
	{
		Assert.Equal(expected, KeyboardLayoutService.IsMicrosoftPinyinDescription(description));
	}

	[Fact]
	public void PlainChineseLayoutUsesOnlyItsOwnUnambiguousConfiguredProfile()
	{
		const string pinyin = "0804:{81D4E9C9-1D3B-41BC-9E6C-4B40BF79E35E}{FA550B04-5AD7-411F-A5AC-CA038EC515D7}";
		Assert.True(KeyboardLayoutService.IsOnlyPinyinProfile(0x0804, ["0409:00000409", pinyin]));
		Assert.False(KeyboardLayoutService.IsOnlyPinyinProfile(0x0804, [pinyin, "0804:00000804"]));
		Assert.False(KeyboardLayoutService.IsOnlyPinyinProfile(0x0804, []));
		Assert.False(KeyboardLayoutService.IsOnlyPinyinProfile(0x1004, [pinyin]));
	}

	[Fact]
	public void PinyinProfileMustMatchBothTheKeyboardAndTheActiveTextService()
	{
		Guid ime = new("81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e");
		Guid pinyin = new("fa550b04-5ad7-411f-a5ac-ca038ec515d7");
		Assert.True(KeyboardLayoutService.IsMicrosoftPinyinProfile(0x08040804, 0x0804, ime, pinyin));
		Assert.False(KeyboardLayoutService.IsMicrosoftPinyinProfile(0x08040804, 0x0804, ime, Guid.Empty));
		Assert.False(KeyboardLayoutService.IsMicrosoftPinyinProfile(0x08040804, 0x0804, Guid.Empty, pinyin));
		Assert.False(KeyboardLayoutService.IsMicrosoftPinyinProfile(0x04090409, 0x0804, ime, pinyin));
	}

	[Theory]
	[InlineData(0u, 1u)]
	[InlineData(1u, 0u)]
	[InlineData(0x18u, 0x19u)]
	[InlineData(0x19u, 0x18u)]
	public void InputClickToggleChangesOnlyTheNativeModeBit(uint current, uint expected)
	{
		Assert.Equal(expected, KeyboardLayoutService.ToggleNativeInputMode(current));
	}

	[Theory]
	[InlineData(0u, 1u)]
	[InlineData(1u, 1u)]
	[InlineData(0x18u, 0x19u)]
	[InlineData(0x19u, 0x19u)]
	public void ClosedImeIsReopenedInChineseWithoutClearingItsOtherConversionFlags(uint current, uint expected)
	{
		Assert.Equal(expected, KeyboardLayoutService.ToggleNativeInputMode(current, isOpen: false));
	}

	[Theory]
	[InlineData(false, 1u, false)]
	[InlineData(false, null, false)]
	[InlineData(true, 1u, true)]
	[InlineData(true, 0x18u, false)]
	[InlineData(true, null, null)]
	[InlineData(null, 1u, true)]
	[InlineData(null, 0u, false)]
	[InlineData(null, null, null)]
	public void InputModeAccountsForOpenStatusAndKeepsFailedQueriesUnknown(bool? isOpen, uint? conversionMode,
		bool? expected)
	{
		Assert.Equal(expected, KeyboardLayoutService.DecodeInputMode(isOpen, conversionMode));
	}

	[Theory]
	[InlineData(false, 0, false)]
	[InlineData(false, 1, false)]
	[InlineData(true, 0, false)]
	[InlineData(true, 1, true)]
	public void InputModeQueryUsesSendStatusSeparatelyFromImeResult(bool sendSucceeded, long messageResult,
		bool expectedChineseMode)
	{
		bool decoded = KeyboardLayoutService.TryDecodeInputModeResult(sendSucceeded, messageResult, out bool chineseMode);

		Assert.Equal(sendSucceeded, decoded);
		Assert.Equal(expectedChineseMode, chineseMode);
	}

	[Theory]
	[InlineData(false, 0, false)]
	[InlineData(false, 1, false)]
	[InlineData(true, 0, true)]
	[InlineData(true, 1, false)]
	public void SetInputModeRequiresDeliveredMessageAndZeroImeResult(bool sendSucceeded, long messageResult,
		bool expectedSuccess)
	{
		Assert.Equal(expectedSuccess,
			KeyboardLayoutService.IsSetConversionModeSuccessful(sendSucceeded, messageResult));
	}

	[Fact]
	public void QueuedInputModeToggleIsCancelledWhenForegroundContextChanges()
	{
		Assert.True(KeyboardLayoutService.IsToggleTargetCurrent(7, 7, 0xE00E0804, 0xE00E0804,
			(nint)0x1234, (nint)0x1234));
		Assert.False(KeyboardLayoutService.IsToggleTargetCurrent(7, 8, 0xE00E0804, 0xE00E0804,
			(nint)0x1234, (nint)0x1234));
		Assert.False(KeyboardLayoutService.IsToggleTargetCurrent(7, 7, 0xE00E0804, 0x04090409,
			(nint)0x1234, (nint)0x1234));
		Assert.False(KeyboardLayoutService.IsToggleTargetCurrent(7, 7, 0xE00E0804, 0xE00E0804,
			(nint)0x1234, (nint)0x5678));
	}
}
