using System.Net;
using System.Net.Http;
using System.Text.Json;
using Glimbar.Core.Proxy;
using Glimbar.Platform.Windows;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class ProxyControlServiceTests
{
	[Fact]
	public async Task HiddenPollKeepsModeAndHistoryAndReopeningRefreshesDetailsAndActions()
	{
		var controller = new Controller();
		using var service = new ProxyControlService(controller, (_, _) =>
			[new ProxyConnection(ProxyClientKind.ClashParty, ProxyTransport.Http, "http://127.0.0.1")]);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		using var changes = new SemaphoreSlim(0);
		service.Changed += () => changes.Release();
		async Task Until(Func<ProxySnapshot, bool> ready)
		{
			while (!ready(service.Snapshot)) await changes.WaitAsync(timeout.Token);
		}

		service.Configure(true, "", "");
		await Until(s => s.IsConnected);
		var initial = service.Snapshot;
		Assert.Equal("A", initial.CurrentNode);
		controller.Mode = "direct";
		controller.Node = "B";
		service.RequestRefresh();
		await Until(s => s.Mode == ProxyMode.Direct);
		Assert.Same(initial.DownloadSamples, service.Snapshot.DownloadSamples);
		Assert.Empty(service.Snapshot.Nodes);
		Assert.Equal(1, controller.Connections);
		Assert.Equal(1, controller.Proxies);

		service.SetSurfaceVisible(true);
		await Until(s => s.CurrentNode == "B");
		Assert.True(controller.Connections >= 2 && controller.Proxies >= 2);
		await service.TestDelayAsync();
		Assert.Equal(78, service.Snapshot.CurrentDelayMs);
		await service.SelectNodeAsync("A");
		Assert.Equal("A", service.Snapshot.CurrentNode);
		Assert.Null(service.Snapshot.CurrentDelayMs);
		await service.SetModeAsync(ProxyMode.Rule);
		Assert.Equal(ProxyMode.Rule, service.Snapshot.Mode);
		controller.TimeoutAfterWrite = true;
		await service.SetModeAsync(ProxyMode.Direct);
		Assert.Equal(ProxyActionState.Failed, service.Snapshot.ActionState);
		controller.TimeoutAfterWrite = false;
		controller.RejectChanges = true;
		await service.SelectNodeAsync("B");
		Assert.Equal(ProxyActionState.Unauthorized, service.Snapshot.ActionState);
		Assert.False(service.Snapshot.Busy);
	}

	private sealed class Controller : HttpMessageHandler
	{
		public volatile string Mode = "rule";
		public volatile string Node = "A";
		public int Connections;
		public int Proxies;
		public bool RejectChanges;
		public bool TimeoutAfterWrite;

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
		{
			string path = request.RequestUri!.AbsolutePath;
			if (request.Content is not null)
			{
				if (RejectChanges) return new(HttpStatusCode.Forbidden);
				using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync(token));
				if (request.Method == HttpMethod.Patch && path == "/configs")
					Mode = body.RootElement.GetProperty("mode").GetString()!;
				else if (request.Method == HttpMethod.Put && path == "/proxies/Group")
					Node = body.RootElement.GetProperty("name").GetString()!;
				else return new(HttpStatusCode.BadRequest);
				return new(HttpStatusCode.NoContent);
			}
			if (path == "/configs" && TimeoutAfterWrite) throw new TaskCanceledException();
			if (path == "/connections") Interlocked.Increment(ref Connections);
			if (path == "/proxies") Interlocked.Increment(ref Proxies);
			string json = path switch
			{
				"/version" => "{}",
				"/configs" => JsonSerializer.Serialize(new { mode = Mode }),
				"/connections" => """{"uploadTotal":32,"downloadTotal":100}""",
				"/proxies" => JsonSerializer.Serialize(new { Group = new { type = "Selector", now = Node, all = new[] { "A", "B" } }, A = new { }, B = new { } }),
				"/proxies/B/delay" => """{"delay":78}""",
				_ => throw new InvalidOperationException(path)
			};
			return new(HttpStatusCode.OK) { Content = new StringContent(json) };
		}
	}
}
