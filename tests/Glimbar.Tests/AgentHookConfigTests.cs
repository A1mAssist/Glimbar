using System.Text.Json.Nodes;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class AgentHookConfigTests
{
	[Theory]
	[InlineData(AgentKind.Claude)]
	[InlineData(AgentKind.Codex)]
	public void JsonRoundTripKeepsLookalikesCustomCommandsAndEmptyGroups(AgentKind agent)
	{
		var generated = JsonNode.Parse(Install(agent, "{}", 1234)!)!["hooks"]!["Stop"]![0]!["hooks"]![0]!;
		string field = agent == AgentKind.Claude ? "url" : "command";
		string target = generated[field]!.GetValue<string>();
		var original = JsonNode.Parse("""
			{"unrelated":"用户配置","hooks":{"SessionEnd":[],"EmptyEvent":[],"Other":[{"hooks":[]}],
			"Stop":[{"hooks":[]},{"hooks":[{"type":"command","command":"user command"}]}],
			"PreToolUse":[{"matcher":"local","hooks":[]}]}}
			""")!;
		var events = original["hooks"]!;
		var custom = events["Stop"]![1]!["hooks"]!.AsArray();
		foreach (string variant in new[]
		{
			target.Replace("source=" + AgentHookInstaller.GetAgentKey(agent), "source=" + AgentHookInstaller.GetAgentKey(agent) + "-custom"),
			target.Replace("/agent?", "/other/agent?"), target.Replace("1234/", "01234/"),
			target.Replace("1234/", "65536/"), "custom " + target, target + "&extra=1"
		})
		{
			var hook = generated.DeepClone();
			hook[field] = variant;
			custom.Add(hook);
		}
		foreach ((string key, JsonNode value) in new (string, JsonNode)[] { ("type", "other"), ("timeout", 4), ("custom", true) })
		{
			var hook = generated.DeepClone();
			hook[key] = value;
			custom.Add(hook);
		}
		events["Other"]![0]!["hooks"]!.AsArray().Add(generated.DeepClone());
		events["PreToolUse"]![0]!["hooks"]!.AsArray().Add(generated.DeepClone());
		events["Stop"]!.AsArray().Add(new JsonObject { ["label"] = "custom", ["hooks"] = new JsonArray(generated.DeepClone()) });
		string input = original.ToJsonString();
		Assert.False(Has(agent, input));
		Assert.Equal(input, Remove(agent, input));
		string installed = Assert.IsType<string>(Install(agent, input, 2468));
		Assert.True(Has(agent, installed));
		Assert.Empty(JsonNode.Parse(installed)!["hooks"]!["SessionEnd"]!.AsArray());
		Assert.Equal(installed, Install(agent, installed, 2468));
		string updated = Assert.IsType<string>(Install(agent, installed, 5678));
		Assert.DoesNotContain(":2468/", updated);
		Assert.Contains(":5678/", updated);
		string removed = Assert.IsType<string>(Remove(agent, updated));
		Assert.False(Has(agent, removed));
		Assert.True(JsonNode.DeepEquals(original, JsonNode.Parse(removed)));
	}

	[Theory]
	[InlineData(AgentKind.Claude)]
	[InlineData(AgentKind.Codex)]
	public void InvalidTargetAlongsideManagedHooksPreventsPartialRemoval(AgentKind agent)
	{
		var installed = JsonNode.Parse(Install(agent, "{}", 1234)!)!;
		installed["hooks"]!["Stop"] = null;
		string input = installed.ToJsonString();
		Assert.False(Has(agent, input));
		Assert.Equal(input, Remove(agent, input));
		Assert.Null(Install(agent, input, 5678));
	}

	[Theory]
	[InlineData(AgentKind.Claude)]
	[InlineData(AgentKind.Codex)]
	public void RemovingOneManagedHookPreservesLaterSiblingsInItsGroup(AgentKind agent)
	{
		var installed = JsonNode.Parse(Install(agent, "{}", 1234)!)!;
		var hooks = installed["hooks"]!["PreToolUse"]![0]!["hooks"]!.AsArray();
		hooks.Add(JsonNode.Parse("""{"type":"command","command":"keep"}"""));
		string updated = Assert.IsType<string>(Install(agent, installed.ToJsonString(), 5678));
		var remaining = JsonNode.Parse(Remove(agent, updated)!);
		Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
			{"hooks":{"PreToolUse":[{"matcher":"*","hooks":[{"type":"command","command":"keep"}]}]}}
			"""), remaining));
	}

	[Fact]
	public void AntigravityOnlyReplacesAnIntactGeneratedBlock()
	{
		const string original = """{"other":{"Stop":[]}}""";
		var agent = AgentKind.Antigravity;
		string installed = Assert.IsType<string>(Install(agent, original, 1234));
		Assert.True(Has(agent, installed));
		Assert.Equal(installed, Install(agent, installed, 1234));
		string updated = Assert.IsType<string>(Install(agent, installed, 5678));
		Assert.DoesNotContain(":1234/", updated);
		Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(Remove(agent, updated)!)));
		var extended = JsonNode.Parse(installed)!;
		extended["glimbar"]!["Stop"]!.AsArray().Add(JsonNode.Parse("""{"type":"command","command":"keep"}"""));
		var numericVariant = JsonNode.Parse(installed)!;
		numericVariant["glimbar"]!["Stop"]![0]!["timeout"] = JsonNode.Parse("3.0");
		foreach (string custom in new[]
		{
			"""{"glimbar":null}""", """{"glimbar":{"other":"source=antigravity"}}""",
			installed.Replace("source=antigravity", "source=antigravity-custom"),
			installed.Replace("curl.exe", "custom curl.exe"), extended.ToJsonString(), numericVariant.ToJsonString()
		})
		{
			Assert.False(Has(agent, custom));
			Assert.Equal(custom, Remove(agent, custom));
			Assert.Null(Install(agent, custom, 5678));
		}
	}

	[Fact]
	public void InvalidTextEncodingAndCommentsAreNotLostDuringUpdates()
	{
		foreach (var agent in new[] { AgentKind.Claude, AgentKind.Codex, AgentKind.Antigravity })
		{
			const string invalid = "{\"value\":\"\uD800\"}";
			Assert.False(Has(agent, invalid));
			Assert.Null(Install(agent, invalid, 1234));
			Assert.Equal(invalid, Remove(agent, invalid));
			string commented = "/* user */\n" + Install(agent, "{}", 1234);
			Assert.Null(Install(agent, commented, 5678));
			Assert.Null(Remove(agent, commented));
		}
	}

	[Theory]
	[InlineData("{\"hooks\":null}")]
	[InlineData("{\"hooks\":[]}")]
	[InlineData("{\"hooks\":{\"Stop\":null}}")]
	[InlineData("{\"hooks\":{\"Stop\":{\"custom\":1}}}")]
	[InlineData("{\"hooks\":{},\"hooks\":{}}")]
	[InlineData("{\"other\":{\"a\":1,\"a\":2}}")]
	[InlineData("{\"other\":\"\\uD800\"}")]
	[InlineData("{ /* user */ }")]
	[InlineData("[")]
	public void UnknownJsonShapesAreNeverReplaced(string text)
	{
		foreach (var agent in new[] { AgentKind.Claude, AgentKind.Codex })
		{
			Assert.False(Has(agent, text));
			Assert.Null(Install(agent, text, 1234));
			Assert.Equal(text, Remove(agent, text));
		}
	}

	private static string? Install(AgentKind agent, string text, int port) => agent switch
	{
		AgentKind.Claude => AgentHookInstaller.AddClaudeHooks(text, port),
		AgentKind.Codex => AgentHookInstaller.AddCodexHooks(text, port),
		AgentKind.Antigravity => AgentHookInstaller.AddAntigravityHooks(text, port),
		_ => throw new ArgumentOutOfRangeException(nameof(agent))
	};

	private static bool Has(AgentKind agent, string text) => agent switch
	{
		AgentKind.Claude => AgentHookInstaller.HasClaudeHooks(text),
		AgentKind.Codex => AgentHookInstaller.HasCodexHooks(text),
		AgentKind.Antigravity => AgentHookInstaller.HasAntigravityBlock(text),
		_ => throw new ArgumentOutOfRangeException(nameof(agent))
	};

	private static string? Remove(AgentKind agent, string text) => agent switch
	{
		AgentKind.Claude => AgentHookInstaller.RemoveClaudeHooks(text),
		AgentKind.Codex => AgentHookInstaller.RemoveCodexHooks(text),
		AgentKind.Antigravity => AgentHookInstaller.RemoveAntigravityBlock(text),
		_ => throw new ArgumentOutOfRangeException(nameof(agent))
	};
}
