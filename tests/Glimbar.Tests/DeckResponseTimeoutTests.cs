using System.IO;
using System.Reflection;
using System.Text;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class DeckResponseTimeoutTests
{
	private const string First = "GET /one HTTP/1.1\r\n\r\n";
	private const string Last = "GET /two HTTP/1.1\r\nConnection: close\r\n\r\n";

	private static readonly Func<Stream, string, Func<DeckRequest, DeckResponse>, CancellationToken, TimeSpan, Task> Process =
		typeof(DeckHttpServer).GetMethod("ProcessRequestsWithTimeoutAsync", BindingFlags.Static | BindingFlags.NonPublic)!
			.CreateDelegate<Func<Stream, string, Func<DeckRequest, DeckResponse>, CancellationToken, TimeSpan, Task>>();

	private sealed class PausableStream(string input, string? pause = null) : MemoryStream(Encoding.ASCII.GetBytes(input))
	{
		public List<(string Phase, CancellationToken Token)> Operations { get; } = [];
		public List<string> Routes { get; } = [];

		public DeckResponse Route(DeckRequest request)
		{
			Routes.Add(request.Path);
			return new DeckResponse(200, "text/plain", "ok"u8.ToArray(), "no-store");
		}

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			Operations.Add(("read", cancellationToken));
			return base.ReadAsync(buffer, cancellationToken);
		}

		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
			new(Record(buffer.Span.StartsWith("HTTP/"u8) ? "headers" : "body", cancellationToken));

		public override Task FlushAsync(CancellationToken cancellationToken) => Record("flush", cancellationToken);

		private Task Record(string phase, CancellationToken token)
		{
			Operations.Add((phase, token));
			return phase == pause ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask;
		}
	}

	[Theory]
	[InlineData("headers", First + Last)]
	[InlineData("body", First + Last)]
	[InlineData("flush", First + Last)]
	[InlineData("headers", "bad\r\n\r\n")]
	[InlineData("body", "POST / HTTP/1.1\r\nContent-Length: 4097\r\n\r\n")]
	public async Task RequestDeadlineInterruptsPausedOutput(string pause, string request)
	{
		using var stream = new PausableStream(request, pause);
		var result = Process(stream, "local", stream.Route, CancellationToken.None, TimeSpan.FromMilliseconds(100));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(pause, stream.Operations[^1].Phase);
		Assert.True(stream.Operations[0].Token.IsCancellationRequested);
		Assert.All(stream.Operations, operation => Assert.Equal(stream.Operations[0].Token, operation.Token));
		Assert.DoesNotContain("/two", stream.Routes);
	}

	[Fact]
	public async Task ShutdownCancelsAnInFlightWriteWithoutWaitingForTheDeadline()
	{
		using var stop = new CancellationTokenSource();
		using var stream = new PausableStream(First + Last, "body");
		var result = Process(stream, "local", stream.Route, stop.Token, TimeSpan.FromSeconds(30));
		Assert.Equal("body", stream.Operations[^1].Phase);
		stop.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(["/one"], stream.Routes);
	}

	[Fact]
	public async Task BufferedKeepAliveRequestsEachGetTheirOwnDeadline()
	{
		using var stream = new PausableStream(First + Last);
		await Process(stream, "local", stream.Route, CancellationToken.None, TimeSpan.FromSeconds(30));
		Assert.Equal(["/one", "/two"], stream.Routes);
		Assert.Equal(["read", "headers", "body", "flush", "headers", "body", "flush"], stream.Operations.Select(op => op.Phase));
		var tokens = stream.Operations.Select(op => op.Token).ToArray();
		Assert.All(tokens[..4], token => Assert.Equal(tokens[0], token));
		Assert.All(tokens[4..], token => Assert.Equal(tokens[4], token));
		Assert.NotEqual(tokens[0], tokens[4]);
	}
}
