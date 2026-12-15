#nullable enable
using System.Text.Json;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class SharedProtocolBoundaryTests
{
	[Theory]
	[InlineData(true, 12)]
	[InlineData(false, 7)]
	public void OptionalMatchersAndUnrelatedNullNodesSurviveHookUpdates(bool claude, int count)
	{
		const string original = """{"hooks":{"Other":null,"Stop":[null,{"hooks":[null,{"type":"user"}]}]}}""";
		var installed = claude ? AgentHookInstaller.AddClaudeHooks(original, 1234) : AgentHookInstaller.AddCodexHooks(original, 1234);
		Assert.NotNull(installed);
		Assert.Equal(claude, AgentHookInstaller.HasClaudeHooks(installed));
		Assert.Equal(!claude, AgentHookInstaller.HasCodexHooks(installed));
		using var document = JsonDocument.Parse(installed);
		var events = document.RootElement.GetProperty("hooks");
		Assert.Equal(count + 1, events.EnumerateObject().Count());
		Assert.False(events.GetProperty("Stop")[2].TryGetProperty("matcher", out _));
		Assert.Equal("*", events.GetProperty("PermissionRequest")[0].GetProperty("matcher").GetString());
		var removed = claude ? AgentHookInstaller.RemoveClaudeHooks(installed) : AgentHookInstaller.RemoveCodexHooks(installed);
		Assert.NotNull(removed);
		using var remaining = JsonDocument.Parse(removed);
		Assert.True(JsonElement.DeepEquals(remaining.RootElement, JsonSerializer.Deserialize<JsonElement>(original)));
	}

	[Fact]
	public void UnknownDeviceMergesDeferredPropertiesUntilReplacement()
	{
		var directory = new DeckStrangerDirectory();
		var first = new Dictionary<string, object> { ["level"] = (byte)3, ["type"] = "headset" };
		var update = new Dictionary<string, object> { ["level"] = (byte)80 };
		Assert.NotNull(directory.Merge("a", null, first, null, false));
		Assert.True(directory.IsUnknown("a"));
		Assert.Null(directory.Merge("a", "Phone", first, false, false));
		Assert.Null(directory.Merge("a", null, update, null, false));
		Assert.NotNull(directory.Merge("a", null, update, true, true));
		Assert.False(directory.IsUnknown("a"));
		var result = directory.Merge("a", null, new Dictionary<string, object>(), true, false);
		Assert.NotNull(result);
		Assert.Equal("Phone", result.Value.Name);
		Assert.Equal("headset", result.Value.Properties["type"]);
		Assert.Equal(80, JsonIntReader.FirstLevel([null, 40, (byte)101, result.Value.Properties["level"]]));
		Assert.Null(JsonIntReader.FirstLevel([null, (byte)255]));
		Assert.True(directory.IsUnknown("a"));
	}
}
