using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AgentHookBridgeTests
{
	[Theory]
	[InlineData(AgentKind.OhMyPi, "omp")]
	[InlineData(AgentKind.Pi, "pi")]
	[InlineData(AgentKind.DeepSeekHarness, "deepseek")]
	[InlineData(AgentKind.OpenCode, "opencode")]
	public void GeneratedBridgesUseNativeHttpWithoutBrowserFetchHeaders(AgentKind kind, string source)
	{
		string script = kind switch
		{
			AgentKind.OhMyPi => AgentHookInstaller.BuildOhMyPiBridge(47823),
			AgentKind.Pi => AgentHookInstaller.BuildPiBridge(47823),
			AgentKind.DeepSeekHarness => AgentHookInstaller.BuildDeepSeekBridge(47823),
			AgentKind.OpenCode => AgentHookInstaller.BuildOpenCodeBridge(47823),
			_ => throw new ArgumentOutOfRangeException(nameof(kind))
		};

		Assert.True(AgentHookInstaller.IsManagedBridge(script, kind));
		Assert.Contains("import http from \"node:http\";", script, StringComparison.Ordinal);
		Assert.Contains("import https from \"node:https\";", script, StringComparison.Ordinal);
		Assert.Contains("postToGlimbar(endpoint, body);", script, StringComparison.Ordinal);
		Assert.Contains("\"content-type\": \"application/json\"", script, StringComparison.Ordinal);
		Assert.Contains("\"content-length\": Buffer.byteLength(body)", script, StringComparison.Ordinal);
		Assert.Contains("request.destroy();", script, StringComparison.Ordinal);
		Assert.Contains("}, 1500);", script, StringComparison.Ordinal);
		Assert.Contains($"/agent?source={source}", script, StringComparison.Ordinal);
		Assert.DoesNotContain("fetch(", script, StringComparison.Ordinal);
		Assert.DoesNotContain("__TRANSPORT__", script, StringComparison.Ordinal);
		Assert.DoesNotContain("__ENDPOINT__", script, StringComparison.Ordinal);
	}
}
