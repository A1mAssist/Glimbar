#nullable enable
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class DeckNullableTests
{
	[Fact]
	public void ActionsWithoutKeysStayInTheMenuAndKeepTheirConfirmationFlags()
	{
		var actions = DeckActionKeyMap.BuiltInActions;
		Assert.Equal(32, actions.Count);
		Assert.Equal(new[] { "game:shot", "game:record", "pc:mic", "movie:full", "work:snip", "pc:desktop",
			"sys:lock", "sys:sleep", "sys:restart", "sys:shutdown" },
			actions.Where(action => DeckActionKeyMap.TryGetKeys(action.Id) is null).Select(action => action.Id));
		Assert.Equal(new[] { "work:close", "sys:sleep", "sys:restart", "sys:shutdown" },
			actions.Where(action => action.Confirm).Select(action => action.Id));
		Assert.Equal(new ushort[] { 91, 18, 71 }, DeckActionKeyMap.TryGetKeys("game:clip"));
		Assert.Null(DeckActionKeyMap.TryGetKeys("GAME:CLIP"));
	}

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

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void PairingExpiresAtTheBoundaryAndOnlyPendingRequestsCanBeCancelled(bool useShortCode)
	{
		var now = DateTimeOffset.UnixEpoch;
		var store = new DeckTicketStore(() => now);
		int changes = 0;
		store.Changed += () => changes++;
		string token = store.StartPairing();
		string? code = store.CurrentPairingCode;
		Assert.NotNull(code);
		now += DeckTicketStore.PairingLifetime;
		Assert.Null(store.TryConfirmPairing(useShortCode ? code : token, "Test", "local"));
		Assert.Null(store.CurrentPairingCode);
		Assert.False(store.IsPairingActive());
		string fresh = store.StartPairing();
		Assert.Null(store.TryConfirmPairing("", "Test", "local"));
		string? shortCode = store.CurrentPairingCode;
		Assert.NotNull(shortCode);
		string? ticket = store.TryConfirmPairing(useShortCode ? shortCode : fresh, "Test", "local");
		Assert.NotNull(ticket);
		Assert.Null(store.TryConfirmPairing(fresh, "Test", "local"));
		Assert.Equal("Test", store.PhoneAwaitingApproval?.Name);
		Assert.Equal(DeckPollState.Expired, store.Poll("").State);
		Assert.Equal(DeckPollState.Waiting, store.Poll(ticket).State);
		store.CancelPairing();
		store.Approve(true);
		Assert.Null(store.PhoneAwaitingApproval);
		Assert.Equal(DeckPollState.Refused, store.Poll(ticket).State);
		Assert.Equal(DeckPollState.Expired, store.Poll(ticket).State);
		Assert.Empty(store.GetPairedDevices());
		Assert.Equal(4, changes);
	}

	[Fact]
	public void ExpiredApprovalsAreDiscardedAndApprovedDevicesCanBeRemoved()
	{
		var now = DateTimeOffset.UnixEpoch;
		var store = new DeckTicketStore(() => now);
		var expired = store.TryConfirmPairing(store.StartPairing(), "Test", "local");
		Assert.NotNull(expired);
		now += DeckTicketStore.ApprovalLifetime;
		Assert.Null(store.PhoneAwaitingApproval);
		Assert.Equal(DeckPollState.Expired, store.Poll(expired).State);
		store.Approve(true);
		Assert.Empty(store.GetPairedDevices());
		var current = store.TryConfirmPairing(store.StartPairing(), "Test", "local");
		Assert.NotNull(current);
		store.Approve(true);
		store.CancelPairing();
		var approved = store.Poll(current);
		Assert.Equal(DeckPollState.Approved, approved.State);
		Assert.Equal(DeckPollState.Expired, store.Poll(current).State);
		now = now.AddMinutes(1);
		var device = store.Authenticate(approved.Token);
		Assert.NotNull(device);
		Assert.Equal(now, device.LastSeen);
		store.RemoveDevice(device.Id);
		Assert.Null(store.Authenticate(approved.Token));
		Assert.Null(store.Authenticate(null));
	}

	[Fact]
	public async Task DesktopDeckOfflineModeOnlyRetainsCurrentPassForThisPc()
	{
		using var host = IslandController.CreateDeckHost();
		Assert.Null(host.PassStore);
		var clock = DateTimeOffset.UnixEpoch;
		var validator = new DeckPassValidator(host.PassStore, (_, _) => throw new InvalidOperationException(), () => clock);
		string json = """{"v":1,"key":"pc","kind":"test","iat":0,"exp":60}""";
		string pass = DeckPassTokenCodec.EncodeBase64Url(Encoding.UTF8.GetBytes(json)) + ".test";
		Assert.Equal(DeckLicenceState.Offline, (await validator.ValidateAsync("pc", null)).State);
		Assert.Equal(DeckLicenceState.Offline, (await validator.ValidateAsync("other", pass)).State);
		Assert.Equal(pass, (await validator.ValidateAsync("pc", pass)).Pass);
		clock = clock.AddSeconds(60);
		Assert.Equal(DeckLicenceState.Offline, (await validator.ValidateAsync("pc", pass)).State);
	}

	[Fact]
	public async Task DesktopDeckHostReportsOfflineWhenItCannotIssueCustomerKeys()
	{
		using var host = IslandController.CreateDeckHost();
		var provider = host.CustomerKeyProvider;
		Assert.NotNull(provider);
		var store = new TestStore("test", null);
		var validator = new DeckPassValidator(store, provider, () => DateTimeOffset.UnixEpoch);
		var report = await validator.ValidateAsync("test", null);
		Assert.Equal(DeckLicenceState.Offline, report.State);
		Assert.Null(report.Pass);
		Assert.Equal(0, store.Requests);
	}

	[Theory]
	[InlineData(null, "unused", false, DeckLicenceState.Offline)]
	[InlineData("test", null, false, DeckLicenceState.SignIn)]
	[InlineData("test", "", false, DeckLicenceState.SignIn)]
	[InlineData("test", "unavailable", false, DeckLicenceState.Offline)]
	[InlineData("test", "available", false, DeckLicenceState.Offline)]
	[InlineData("test", "available", true, DeckLicenceState.Refused)]
	public async Task StoreFailuresRetainTheirDistinctResults(string? ticket, string? key, bool refused, DeckLicenceState expected)
	{
		var store = new TestStore(ticket, refused ? new DeckPassAnswer(null, true) : null);
		var validator = new DeckPassValidator(store, (_, _) => key == "unavailable"
			? throw new DeckKeyUnavailableException("offline") : Task.FromResult(key), () => DateTimeOffset.UnixEpoch);
		var report = await validator.ValidateAsync("test", null);
		Assert.Equal(expected, report.State);
		Assert.Null(report.Pass);
		Assert.Equal(key == "available" ? 1 : 0, store.Requests);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("invalid")]
	public void MissingOrMalformedPassCannotBeVerified(string? pass)
	{
		Assert.False(DeckPassTokenCodec.TryParseToken(pass, out _));
		Assert.False(DeckPassTokenCodec.VerifyTokenSignature(pass, [], out _));
	}

	private sealed class TestStore(string? ticket, DeckPassAnswer? answer) : IDeckPassStore
	{
		public int Requests { get; private set; }
		public Task<string?> GetTicket(CancellationToken cancellationToken) => Task.FromResult(ticket);
		public Task<DeckPassAnswer?> RequestPass(string key, string subject, CancellationToken cancellationToken)
		{
			Requests++;
			return Task.FromResult(answer);
		}
	}
}

public sealed class DeckRequestStreamTests
{
	private sealed class TestStream(string request, int chunk) : MemoryStream
	{
		private readonly byte[] _input = Encoding.ASCII.GetBytes(request);
		private int _offset;
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			int count = Math.Min(Math.Min(chunk, buffer.Length), _input.Length - _offset);
			_input.AsMemory(_offset, count).CopyTo(buffer);
			_offset += count;
			return ValueTask.FromResult(count);
		}
	}

	private static async Task<string> Run(string input, int chunk, List<DeckRequest> requests)
	{
		var method = typeof(DeckHttpServer).GetMethod("ProcessRequestsAsync", BindingFlags.Static | BindingFlags.NonPublic);
		Assert.NotNull(method);
		var process = method.CreateDelegate<Func<Stream, string, Func<DeckRequest, DeckResponse>, CancellationToken, Task>>();
		using var stream = new TestStream(input, chunk);
		await process(stream, "local", request =>
		{
			requests.Add(request);
			return new DeckResponse(200, "text/plain", "ok"u8.ToArray(), "no-store");
		}, CancellationToken.None);
		return Encoding.ASCII.GetString(stream.ToArray());
	}

	[Theory]
	[InlineData(1)]
	[InlineData(4096)]
	public async Task SplitAndBufferedRequestsStopAfterConnectionClose(int chunk)
	{
		const string input = "POST /one HTTP/1.1\r\nHost: test\r\nContent-Length: 2\r\n\r\n{}" +
			"GET /two HTTP/1.1\r\nConnection: Close\r\n\r\nGET /three HTTP/1.1\r\n\r\n";
		var requests = new List<DeckRequest>();
		string output = await Run(input, chunk, requests);
		Assert.Equal(new[] { "/one", "/two" }, requests.Select(request => request.Path));
		Assert.Equal("{}", Encoding.ASCII.GetString(requests[0].Body));
		Assert.Equal("test", requests[0].Host);
		Assert.Equal("local", requests[0].Address);
		Assert.Contains(DeckHttpHandler.SecurityHeaders + "Connection: keep-alive", output);
		Assert.EndsWith("Connection: close\r\n\r\nok", output);
	}

	[Theory]
	[InlineData(512)]
	[InlineData(16384)]
	public async Task BodyReadBeyondTheHeaderBufferPreservesTheNextRequest(int chunk)
	{
		string payload = new string('a', DeckHttpHandler.MaxRequestBodyBytes);
		string input = $"POST /one HTTP/1.1\r\nContent-Length: {payload.Length}\r\nX-Description: {new string('b', 13000)}\r\n\r\n{payload}" +
			"GET /two HTTP/1.1\r\nConnection: close\r\n\r\n";
		var requests = new List<DeckRequest>();
		await Run(input, chunk, requests);
		Assert.Equal(new[] { "/one", "/two" }, requests.Select(request => request.Path));
		Assert.Equal(payload, Encoding.ASCII.GetString(requests[0].Body));
	}

	[Theory]
	[InlineData("incomplete", "")]
	[InlineData("invalid\r\n\r\n", "HTTP/1.1 400")]
	[InlineData("POST / HTTP/1.1\r\nContent-Length: -1\r\n\r\n", "HTTP/1.1 400")]
	[InlineData("POST / HTTP/1.1\r\nContent-Length: 4097\r\n\r\n", "HTTP/1.1 413")]
	[InlineData("POST / HTTP/1.1\r\nContent-Length: 2\r\n\r\na", "")]
	public async Task IncompleteOrInvalidRequestsNeverReachTheHandler(string input, string expected)
	{
		var requests = new List<DeckRequest>();
		string output = await Run(input, 7, requests);
		Assert.Empty(requests);
		if (expected.Length == 0) Assert.Empty(output);
		else Assert.StartsWith(expected, output);
	}
}
