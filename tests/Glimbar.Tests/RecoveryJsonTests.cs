using System.Text.Json;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class RecoveryJsonTests
{
	[Fact]
	public void TrialStateKeepsLegacyNamesAndTimeOffsets()
	{
		const string json = """
            {"TrialSurface":"glass","TrialStartedAt":"2026-01-02T08:00:00+08:00","RunningSince":null,
             "LastAliveAt":null,"Crashes":["2026-01-02T09:00:00+08:00"],"RevertedFrom":"acrylic"}
            """;
		var type = RecoveryStateJsonContext.Default.SurfaceSafetyState;
		var state = JsonSerializer.Deserialize(json, type);
		Assert.NotNull(state);
		Assert.Equal("glass", state.TrialSurface);
		Assert.Equal(TimeSpan.FromHours(8), Assert.Single(state.Crashes).Offset);
		Assert.Equal(TimeSpan.FromHours(8), state.TrialStartedAt?.Offset);
		Assert.Null(state.RunningSince);
		using var written = JsonDocument.Parse(JsonSerializer.Serialize(state, type));
		Assert.Equal(["TrialSurface", "TrialStartedAt", "RunningSince", "LastAliveAt", "Crashes", "RevertedFrom"],
			written.RootElement.EnumerateObject().Select(property => property.Name));
	}

	[Fact]
	public void WallpaperStateCanRoundTripAnInactivePlayer()
	{
		var type = RecoveryStateJsonContext.Default.WallpaperSafetyState;
		var state = JsonSerializer.Deserialize("""{"PlayingSince":null,"PlayedBgra":true,"KeepBgra":false}""", type);
		Assert.NotNull(state);
		Assert.Null(state.PlayingSince);
		Assert.True(state.PlayedBgra);
		Assert.False(state.KeepBgra);
		Assert.Equal(state, JsonSerializer.Deserialize(JsonSerializer.Serialize(state, type), type));
	}

	[Fact]
	public void TranslationFilesCanStillUseCommentsAndTrailingCommas()
	{
		var values = JsonSerializer.Deserialize("{/* translation */\"Close\":\"关闭\",}", LocalizationDictionaryJsonContext.Default.Translations);
		Assert.Equal("关闭", values?["Close"]);
	}
}
