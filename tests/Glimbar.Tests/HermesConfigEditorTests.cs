using static Glimbar.Core.Deck.Protocol.AgentHookInstaller;

namespace Glimbar.Tests;

public sealed class HermesConfigEditorTests
{
	private const string Begin = "# Glimbar: begin (AI agents on the island; Disconnect in Glimbar removes this)\n";
	private const string End = "# Glimbar: end\n";
	private const string Parents = "hooks:\n  outbound:\n";
	private const string Inbound = "  inbound:\n    - name: existing\n      enabled: true\n";
	private const string Later = "    # 用户追加\n    - name: later\n      url: https://example.invalid/path\n      events: [one, two]\n";
	private const string Sibling = "  other: keep\nroot: '保留'\n";
	private const string Entry = "    - name: glimbar\n" +
		"      url: http://127.0.0.1:1234/agent?source=hermes\n" +
		"      events: [on_session_start, pre_llm_call, pre_tool_call, on_human_input_request, on_human_input_resolved, on_session_end, agent_loop_stopped]\n" +
		"      timeout: 2\n";
	private const string Marked = "    " + Begin + Entry + "    " + End;

	[Theory]
	[InlineData("")]
	[InlineData("hooks:\n")]
	[InlineData("hooks:\n" + Inbound)]
	[InlineData(Parents + Inbound)]
	public void NewMarkersOwnOnlyTheItemAndKeepLaterListAndMappingSiblings(string input)
	{
		string installed = Assert.IsType<string>(UpsertAntigravityConfig(input, 1234));
		string inbound = input.Contains(Inbound) ? Inbound : "";
		Assert.Equal(Parents + Marked + inbound, installed);
		Assert.Equal(Parents + inbound, RemoveAntigravityConfig(installed));
		string appended = installed.Replace(End, End + Later) + Sibling;
		AssertRoundTrip(appended, Parents + Later + inbound + Sibling);
	}

	[Theory]
	[InlineData(Begin + Parents + Entry + End)]
	[InlineData("hooks:\n  " + Begin + "  outbound:\n" + Entry + "  " + End)]
	[InlineData(Parents + "  " + Begin + Entry + "  " + End)]
	public void LegacyDisconnectAndPortUpdateLeaveSharedParentsInPlace(string legacy)
	{
		Assert.Equal(Parents, RemoveAntigravityConfig(legacy));
		Assert.Equal(Parents + Marked, UpsertAntigravityConfig(legacy, 1234));
		AssertRoundTrip(legacy + Later + Inbound + Sibling, Parents + Later + Inbound + Sibling);
	}

	[Fact]
	public void LegacySectionWithExistingInboundAndLaterOutboundSurvivesReconnect()
	{
		const string prefix = "# header\n\nhooks:\n" + Inbound;
		const string legacy = prefix + "  " + Begin + "  outbound:\n" + Entry + "  " + End + Later + Sibling + "\n";
		const string expected = prefix + "  outbound:\n" + Later + Sibling + "\n";
		AssertRoundTrip(legacy.ReplaceLineEndings("\r\n"), expected.ReplaceLineEndings("\r\n"));
	}

	[Theory]
	[InlineData("hooks: # shared\n  outbound: # shared\n  - name: one\n    events:\n    - example\n  inbound: []\n")]
	[InlineData("hooks:\n    outbound:\n        - name: one\n          url: https://example.invalid\n    inbound: {}\n\n")]
	[InlineData(Parents + Entry + Later + "  next: keep")]
	[InlineData("nested:\n  hooks:\n    outbound: []\n" + Parents + Later)]
	public void ExistingItemsCommentsAndWhitespaceStayVerbatim(string original)
	{
		Assert.False(HasAntigravityConfig(original));
		Assert.Equal(original, RemoveAntigravityConfig(original));
		string installed = Assert.IsType<string>(UpsertAntigravityConfig(original, 1234));
		AssertRoundTrip(installed, original);
	}

	[Theory]
	[InlineData("hooks: {}\n")]
	[InlineData("hooks:\n  outbound: []\n")]
	[InlineData("hooks:\n  outbound:\n    unexpected: value\n")]
	[InlineData("hooks:\n  outbound:\n\t- name: user\n")]
	[InlineData("hooks:\n  outbound:\n    - name: user\n   inbound: []\n")]
	[InlineData(Parents + Marked + "hooks:\n")]
	[InlineData(Parents + Marked + "  outbound:\n")]
	[InlineData(Parents + Marked + "      extra: keep\n")]
	[InlineData(Parents + Marked + "    - name: one\n      name: two\n")]
	[InlineData(Parents + Marked + "    - name: 'unterminated\n")]
	[InlineData(Parents + Marked + "    - name: later\n      events: [invalid\n")]
	[InlineData(Parents + Marked + "other: ,bad\n")]
	[InlineData("hooks:\n  inbound:\n" + Marked)]
	[InlineData("text: |\n  " + Begin + Entry + "  " + End)]
	[InlineData(Parents + Marked + Marked)]
	[InlineData(Parents + Begin + Entry)]
	[InlineData(Parents + End + Begin + Entry)]
	[InlineData(Parents + "    " + Begin + Entry + Later + "    " + End)]
	[InlineData("---\n" + Parents + Marked + "---\nother: value\n")]
	public void AmbiguousYamlAndUnrecognizedMarkersStayUntouched(string input) => AssertUnchanged(input);

	[Fact]
	public void ChangesInsideTheGeneratedItemInvalidateOwnership()
	{
		const string input = Parents + Marked + Later;
		AssertUnchanged(input.Replace("source=hermes", "source=hermes-custom"));
		AssertUnchanged(input.Replace(":1234/", ":01234/"));
		AssertUnchanged(input.Replace("name: glimbar", "name: local"));
		AssertUnchanged(input.Replace("timeout: 2", "timeout: 3"));
		AssertUnchanged(input.Replace("pre_llm_call, ", ""));
		AssertUnchanged(input.Replace(Begin, "# Glimbar: begin\n"));
	}

	private static void AssertUnchanged(string text)
	{
		Assert.False(HasAntigravityConfig(text));
		Assert.Null(UpsertAntigravityConfig(text, 5678));
		Assert.Equal(text, RemoveAntigravityConfig(text));
	}

	private static void AssertRoundTrip(string installed, string expected)
	{
		Assert.True(HasAntigravityConfig(installed));
		string removed = RemoveAntigravityConfig(installed);
		Assert.Equal(expected, removed);
		Assert.False(HasAntigravityConfig(removed));
		Assert.Equal(removed, RemoveAntigravityConfig(removed));
		string updated = Assert.IsType<string>(UpsertAntigravityConfig(installed, 5678));
		Assert.Contains(":5678/agent?source=hermes", updated);
		Assert.Equal(updated, UpsertAntigravityConfig(updated, 5678));
		Assert.Equal(updated, UpsertAntigravityConfig(removed, 5678));
		Assert.Equal(expected, RemoveAntigravityConfig(updated));
	}
}
