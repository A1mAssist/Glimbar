using System.IO.Pipes;
using System.Text;
using Glimbar.Core.Proxy;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class ProxyCoreTests
{
	[Fact]
	public void CountersUseElapsedTimeAcrossHiddenGapAndResetOnControllerRestart()
	{
		var traffic = new ProxyTrafficTracker();
		traffic.Record(2, 1000, 10000);
		Assert.False(traffic.TryRecord(2.1, 1001, 10002, out _));
		var afterGap = traffic.Record(12.5, 1105, 11050);
		Assert.Equal(10, afterGap.UploadBytesPerSecond);
		Assert.Equal(100, afterGap.DownloadBytesPerSecond);
		Assert.True(traffic.Record(13.5, 0, 0).Reset);
		Assert.Equal(900, traffic.Record(14.5, 80, 900).DownloadBytesPerSecond);
	}

	[Fact]
	public async Task PipeDecodesChunkedUtf8BeforeReturningTheBuffer()
	{
		string pipeName = "glimbar-test-" + Guid.NewGuid().ToString("N");
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		using var client = new HttpClient();
		using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
			PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
		var connection = new ProxyConnection(ProxyClientKind.ClashParty, ProxyTransport.NamedPipe, pipeName);
		var response = ProxyHttpTransport.SendAsync(client, connection, HttpMethod.Get, "/proxies", null, 5000, timeout.Token,
			static (status, body) => (status, proxies: ProxyApiParser.ParseProxies(body, ProxyMode.Rule)));
		await server.WaitForConnectionAsync(timeout.Token);
		using var reader = new StreamReader(server, Encoding.ASCII, leaveOpen: true);
		Assert.Equal("GET /proxies HTTP/1.1", await reader.ReadLineAsync(timeout.Token));
		while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }
		byte[] json = Encoding.UTF8.GetBytes("""{"代理":{"type":"Selector","now":"东京","all":["东京"]},"东京":{"type":"Vless"}}""");
		await server.WriteAsync("HTTP/1.1 200 OK\r\ntRaNsFeR-eNcOdInG: chunked\r\n\r\n3;key=value\r\n"u8.ToArray(), timeout.Token);
		await server.WriteAsync(json.AsMemory(0, 3), timeout.Token);
		await server.WriteAsync(Encoding.ASCII.GetBytes($"\r\n{json.Length - 3:X}\r\n"), timeout.Token);
		await server.WriteAsync(json.AsMemory(3), timeout.Token);
		await server.WriteAsync("\r\n0\r\n\r\n"u8.ToArray(), timeout.Token);
		server.Dispose();
		var (status, proxies) = await response;
		Assert.Equal(200, status);
		Assert.Equal("代理", proxies.GroupName);
		Assert.Equal("东京", proxies.CurrentNode);
	}

	[Fact]
	public void ModeParsingHandlesUnknownNestedAndMalformedInput()
	{
		Assert.Equal(ProxyMode.Rule, ProxyApiParser.ParseModeValue(" rule "));
		Assert.Equal(ProxyMode.Global, ProxyApiParser.ParseModeValue("GLOBAL"));
		Assert.Equal(ProxyMode.Direct, ProxyApiParser.ParseModeValue("direct"));
		Assert.Equal("global", ProxyApiParser.FormatModeValue(ProxyMode.Global));

		Assert.True(ProxyApiParser.TryParseMode("{\"meta\":{\"nested\":[1,2]},\"mode\":\"global\"}", out ProxyMode global));
		Assert.Equal(ProxyMode.Global, global);
		Assert.False(ProxyApiParser.TryParseMode("{\"mode\":1}", out _));
		Assert.False(ProxyApiParser.TryParseMode("{broken", out _));
		Assert.False(ProxyApiParser.TryParseMode("{\"mode\":\"direct\"} {}", out _));
	}

	[Fact]
	public void TrafficDelayAndHelloParsersClampAndRejectBadData()
	{
		Assert.True(ProxyApiParser.TryParseTraffic("{\"uploadTotal\":123,\"downloadTotal\":-9}", out long upload, out long download));
		Assert.Equal(123, upload);
		Assert.Equal(0, download);
		Assert.False(ProxyApiParser.TryParseTraffic("[1,2]", out _, out _));

		Assert.True(ProxyApiParser.TryParseDelay("{\"delay\":87}", out int delay));
		Assert.Equal(87, delay);
		Assert.False(ProxyApiParser.TryParseDelay("{\"delay\":0}", out _));
		Assert.False(ProxyApiParser.TryParseDelay("{\"delay\":\"87\"}", out _));
		Assert.False(ProxyApiParser.TryParseDelay("broken", out _));

		Assert.True(ProxyApiParser.IsConcordHello("{\"hello\":\"ConCord\"}"));
		Assert.False(ProxyApiParser.IsConcordHello("{\"hello\":1}"));
		Assert.False(ProxyApiParser.IsConcordHello("broken"));
	}

	[Fact]
	public void SelectorResponseFiltersAdsAndResolvesCurrentLeaf()
	{
		const string json = """
		{
		  "proxies": {
		    "Proxy": { "type": "Selector", "now": "US", "all": ["US", "JP", "剩余流量 10G", "https://example.com", "DIRECT"] },
		    "US": { "type": "Vless", "history": [{ "delay": 120 }, { "delay": 88 }] },
		    "JP": { "type": "Vless", "history": [{ "delay": 200 }] }
		  }
		}
		""";

		ProxyProxies proxies = ProxyApiParser.ParseProxies(json, ProxyMode.Rule);

		Assert.Equal("Proxy", proxies.GroupName);
		Assert.Equal("US", proxies.SelectedName);
		Assert.Equal("US", proxies.CurrentNode);
		Assert.Equal(88, proxies.DelayMs);
		Assert.Collection(proxies.Nodes,
			node => { Assert.Equal("US", node.Name); Assert.Equal(88, node.DelayMs); Assert.True(node.IsCurrent); },
			node => { Assert.Equal("JP", node.Name); Assert.Equal(200, node.DelayMs); Assert.False(node.IsCurrent); });
	}

	[Fact]
	public void GlobalModeSelectsGlobalGroupAndMalformedResponsesAreEmpty()
	{
		const string json = """
		{
		  "proxies": {
		    "Auto": { "type": "Selector", "now": "US", "all": ["US", "JP"] },
		    "GLOBAL": { "type": "Selector", "now": "JP", "all": ["JP", "US"] },
		    "US": { "type": "Vless", "history": [{ "delay": 80 }] },
		    "JP": { "type": "Vless", "history": [{ "delay": 50 }] }
		  }
		}
		""";
		ProxyProxies global = ProxyApiParser.ParseProxies(json, ProxyMode.Global);
		Assert.Equal("GLOBAL", global.GroupName);
		Assert.Equal("JP", global.CurrentNode);
		Assert.Equal(50, global.DelayMs);

		ProxyProxies bad = ProxyApiParser.ParseProxies("{broken", ProxyMode.Direct);
		Assert.Equal(ProxyMode.Direct, bad.Mode);
		Assert.Equal("", bad.GroupName);
		Assert.Empty(bad.Nodes);
		Assert.Null(bad.DelayMs);
		Assert.False(ProxyApiParser.IsUsableNodeName("www.example.com"));
		Assert.False(ProxyApiParser.IsUsableNodeName("套餐到期"));
		Assert.True(ProxyApiParser.IsUsableNodeName("Tokyo 01"));
	}

	[Fact]
	public void ControllerConfigReadersHandleCommonFormats()
	{
		Assert.True(ProxyConfigParser.ParseVergeControllerEnabled("enable_external_controller: true\n"));
		Assert.False(ProxyConfigParser.ParseVergeControllerEnabled("enable_external_controller: false\n"));
		ProxyHttpConfig clash = ProxyConfigParser.ParseClashController("external-controller: 127.0.0.1:9097\nsecret: 'token'\n");
		Assert.Equal("127.0.0.1:9097", clash.Address);
		Assert.Equal("token", clash.Secret);

		const string flclash = """
		{ "flutter.config": "{\"patchClashConfig\":{\"external-controller\":\"0.0.0.0:9090\",\"secret\":\"s\"}}" }
		""";
		ProxyHttpConfig fl = ProxyConfigParser.ParseFlClashPreferences(flclash);
		Assert.Equal("http://127.0.0.1:9090", fl.Address);
		Assert.Equal("s", fl.Secret);
	}
}
