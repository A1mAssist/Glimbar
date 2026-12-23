using System.Text.Json;
using Glimbar.Core.Protocol;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AgentHookInstallerTests
{
	[Fact]
	public void ClaudeHooksAreIdempotentAndPreserveUnrelatedConfig()
	{
		const string original = """
		{
		  "model": "sonnet",
		  "hooks": {
		    "PreToolUse": [
		      { "matcher": "Bash", "hooks": [ { "type": "command", "command": "echo user" } ] }
		    ]
		  }
		}
		""";

		string? once = AgentHookInstaller.AddClaudeHooks(original, 6132);
		Assert.NotNull(once);
		Assert.True(AgentHookInstaller.HasClaudeHooks(once));
		Assert.Equal(once, AgentHookInstaller.AddClaudeHooks(once, 6132));
		Assert.Contains("echo user", once, StringComparison.Ordinal);
		using (JsonDocument document = JsonDocument.Parse(once))
		{
			Assert.Equal("sonnet", document.RootElement.GetProperty("model").GetString());
		}

		string? removed = AgentHookInstaller.RemoveClaudeHooks(once);
		Assert.NotNull(removed);
		Assert.False(AgentHookInstaller.HasClaudeHooks(removed));
		Assert.Contains("echo user", removed, StringComparison.Ordinal);
		using (JsonDocument document = JsonDocument.Parse(removed))
		{
			Assert.Equal("sonnet", document.RootElement.GetProperty("model").GetString());
		}
	}

	[Fact]
	public void JsonHooksRefuseMalformedCommentsAndInvalidPorts()
	{
		Assert.Null(AgentHookInstaller.AddClaudeHooks("{not json", 6132));
		Assert.Equal("{not json", AgentHookInstaller.RemoveClaudeHooks("{not json"));
		Assert.Null(AgentHookInstaller.AddCodexHooks("{\"model\":\"x\"} // comment", 6132));
		Assert.Null(AgentHookInstaller.AddClaudeHooks("{\"model\":\"x\"}", 0));
		Assert.Null(AgentHookInstaller.AddClaudeHooks("{\"model\":\"x\"}", 70_000));
		Assert.False(AgentHookInstaller.HasCopilotHooks("not json"));
	}

	[Fact]
	public void TomlHooksRoundTripAndRejectBrokenMarkers()
	{
		const string original = "theme = \"dark\"\n";
		string? added = AgentHookInstaller.AddKimiCodeHooks(original, 3100);
		Assert.NotNull(added);
		Assert.True(AgentHookInstaller.HasKimiCodeHooks(added));
		Assert.StartsWith(original, added, StringComparison.Ordinal);
		Assert.Contains("[[hooks]]", added, StringComparison.Ordinal);
		Assert.Contains("event = \"PreToolUse\"", added, StringComparison.Ordinal);
		Assert.Equal(added, AgentHookInstaller.AddKimiCodeHooks(added, 3100));
		Assert.Equal(original, AgentHookInstaller.RemoveKimiCodeHooks(added));

		const string duplicateBegin = """
		# glimbar:kiki:begin
		theme = "dark"
		# glimbar:kiki:begin
		# glimbar:kiki:end
		""";
		Assert.False(AgentHookInstaller.HasKikiHooks(duplicateBegin));
		Assert.Null(AgentHookInstaller.AddKikiHooks(duplicateBegin, 3100));
		Assert.Null(AgentHookInstaller.RemoveKikiHooks(duplicateBegin));

		const string reversed = "# glimbar:kiki:end\ntheme = \"dark\"\n# glimbar:kiki:begin\n";
		Assert.Null(AgentHookInstaller.AddKikiHooks(reversed, 3100));
		Assert.Null(AgentHookInstaller.RemoveKimiCodeHooks("# glimbar:kimicode:end\n"));
	}

	[Fact]
	public void GeneratedUrlsAndCommandsKeepTheirPortAndAgent()
	{
		Assert.Equal("http://127.0.0.1:5555/agent?source=claude", AgentHookInstaller.BuildAgentUrl(5555, Core.Agents.AgentKind.Claude));
		string codexCommand = AgentHookInstaller.BuildCodexCommand(5555);
		Assert.Contains("127.0.0.1:5555/agent?source=codex", codexCommand, StringComparison.Ordinal);
		Assert.EndsWith("; exit 0;", codexCommand, StringComparison.Ordinal);
		Assert.Contains("codex", AgentHookInstaller.BuildAgentUrl(5555, Core.Agents.AgentKind.Codex), StringComparison.Ordinal);
	}

	[Fact]
	public void ShortCodexHooksSurviveStartupAndPortChangesWithoutDuplicates()
	{
		const string original = """
		{"hooks":{"PreToolUse":[{"matcher":"*","hooks":[{"type":"command","command":"echo user"}]}]}}
		""";
		string configured = AgentHookInstaller.AddCodexHooks(original, 47823)!
			.Replace("-m 2 ", "-m 1 ", StringComparison.Ordinal);
		int interrupt = configured.IndexOf("\"Interrupt\"", StringComparison.Ordinal);
		configured = configured[..interrupt].Replace("\"timeout\": 3", "\"timeout\": 8", StringComparison.Ordinal) + configured[interrupt..];
		using var compact = JsonDocument.Parse(configured);
		configured = JsonSerializer.Serialize(compact.RootElement);
		Assert.True(AgentHookInstaller.HasCodexHooks(configured));
		Assert.Equal(configured, AgentHookInstaller.AddCodexHooks(configured, 47823));
		string? moved = AgentHookInstaller.AddCodexHooks(configured, 5555);
		Assert.NotNull(moved);
		using var expected = JsonDocument.Parse(configured.Replace(":47823/", ":5555/", StringComparison.Ordinal));
		using var actual = JsonDocument.Parse(moved);
		Assert.True(JsonElement.DeepEquals(expected.RootElement, actual.RootElement));
		string? removed = AgentHookInstaller.RemoveCodexHooks(moved);
		Assert.NotNull(removed);
		Assert.Contains("echo user", removed, StringComparison.Ordinal);
		Assert.DoesNotContain("curl.exe", removed, StringComparison.Ordinal);

		string custom = configured.Replace("exit 0;", "echo user; exit 0;", StringComparison.Ordinal);
		Assert.False(AgentHookInstaller.HasCodexHooks(custom));
		Assert.Equal(custom, AgentHookInstaller.RemoveCodexHooks(custom));
	}

	[Fact]
	public void LegacyCodexCurlHookIsUpgradedInPlace()
	{
		const string legacyCommand = "curl.exe -s -m 2 --data-binary \"@-\" \"http://127.0.0.1:5555/agent?source=codex\"";
		string original = """
		{
		  "hooks": {
		    "PreToolUse": [
		      { "matcher": "*", "hooks": [ { "type": "command", "command": "curl.exe -s -m 2 --data-binary \"@-\" \"http://127.0.0.1:5555/agent?source=codex\"", "timeout": 3 } ] },
		      { "matcher": "*", "hooks": [ { "type": "command", "command": "echo keep-me", "timeout": 3 } ] }
		    ]
		  }
		}
		""";
		Assert.True(AgentHookInstaller.HasCodexHooks(original));
		string? migrated = AgentHookInstaller.AddCodexHooks(original, 5555);
		Assert.NotNull(migrated);
		Assert.Equal(migrated, AgentHookInstaller.AddCodexHooks(migrated!, 5555));
		Assert.Contains("echo keep-me", migrated, StringComparison.Ordinal);
		using JsonDocument document = JsonDocument.Parse(migrated!);
		JsonElement hooks = document.RootElement.GetProperty("hooks").GetProperty("PreToolUse");
		JsonElement[] commands = hooks.EnumerateArray().SelectMany(group => group.GetProperty("hooks").EnumerateArray()).ToArray();
		Assert.Contains(commands, hook => hook.GetProperty("command").GetString() == AgentHookInstaller.BuildCodexCommand(5555));
		Assert.Contains(commands, hook => hook.GetProperty("command").GetString() == "echo keep-me");
		Assert.DoesNotContain(commands, hook => hook.GetProperty("command").GetString() == legacyCommand);

		string custom = original.Replace("\"timeout\": 3", "\"timeout\": 4", StringComparison.Ordinal);
		Assert.False(AgentHookInstaller.HasCodexHooks(custom));
	}
}
