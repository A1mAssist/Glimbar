#nullable enable
using System.Text;
using System.Text.Json;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class DeckHttpHandlerTests
{
	private readonly RecordingSurface _surface = new();
	private readonly DeckTicketStore _tickets;
	private readonly DeckHttpHandler _handler;
	private readonly string _authorization;
	private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

	public DeckHttpHandlerTests()
	{
		_tickets = new DeckTicketStore(() => _now);
		var pending = _tickets.TryConfirmPairing(_tickets.StartPairing(), "Test phone", "local");
		Assert.NotNull(pending);
		_tickets.Approve(true);
		_authorization = "Bearer " + _tickets.Poll(pending).Token;
		_handler = new DeckHttpHandler(_surface, _tickets, () => new HashSet<string> { "test" }, "",
			() => _now, (_, _) => new CancellationTokenSource(), () => DeckLicenceReport.Default);
	}

	private DeckRequest Request(string path, string json = "{}", string method = "POST") =>
		new(method, path, "test", "Application/Json; charset=utf-8", _authorization, Encoding.UTF8.GetBytes(json), "local", "Test");

	private JsonElement Data(DeckRequest request)
	{
		var response = _handler.RouteRequest(request);
		Assert.Equal(200, response.Status);
		Assert.Equal("application/json", response.ContentType);
		Assert.Equal("no-store", response.Cache);
		using var document = JsonDocument.Parse(response.Body);
		var reply = document.RootElement;
		Assert.True(reply.GetProperty("success").GetBoolean());
		Assert.Equal(JsonValueKind.Null, reply.GetProperty("error").ValueKind);
		return reply.GetProperty("data").Clone();
	}

	[Theory]
	[InlineData("/api/action", """{"id":"media:next"}""", "execute media:next")]
	[InlineData("/api/action", """{"id":"app:one"}""", "execute app:one")]
	[InlineData("/api/apps/add", """{"id":"choice:two"}""", "pin choice:two")]
	[InlineData("/api/apps/remove", """{"id":"app:one"}""", "unpin app:one")]
	[InlineData("/api/mouse", """{"op":"move","dx":2001,"dy":-2001}""", "move 2000 -2000")]
	[InlineData("/api/mouse", """{"op":"click","button":"middle"}""", "click middle")]
	[InlineData("/api/mouse", """{"op":"press","button":"left"}""", "press left")]
	[InlineData("/api/mouse", """{"op":"release","button":"right"}""", "release right")]
	[InlineData("/api/mouse", """{"op":"scroll","amount":-51}""", "scroll -50")]
	[InlineData("/api/mouse", """{"op":"sidescroll","amount":51}""", "sidescroll 50")]
	[InlineData("/api/mouse", """{"op":"zoom","amount":11}""", "zoom 10")]
	[InlineData("/api/type", """{"text":" hi "}""", "type  hi ")]
	[InlineData("/api/key", """{"key":"tab"}""", "key tab 1")]
	[InlineData("/api/key", """{"key":"enter","times":20}""", "key enter 20")]
	[InlineData("/api/volume", """{"level":0}""", "volume 0")]
	[InlineData("/api/seek", """{"position":1}""", "seek 1")]
	[InlineData("/api/phone/battery", """{"percent":0}""", "battery 0 False ")]
	[InlineData("/api/phone/battery", """{"percent":100,"charging":true,"name":" My phone "}""", "battery 100 True My phone")]
	public void PostDispatchesOneCommandWithNormalizedArguments(string path, string json, string expected)
	{
		int authorizations = 0;
		_handler.RequestAuthorized += () => authorizations++;
		Assert.Equal(JsonValueKind.Null, Data(Request(path, json)).ValueKind);
		Assert.Equal(expected, Assert.Single(_surface.Calls));
		Assert.Equal(1, authorizations);
	}

	[Theory]
	[InlineData("/api/unknown", "{}", 404, "Not found")]
	[InlineData("/api/action", """{"id":"absent"}""", 404, "Unknown action")]
	[InlineData("/api/apps/remove", """{"id":"media:next"}""", 404, "Unknown app")]
	[InlineData("/api/apps/add", "{}", 400, "id must be a string")]
	[InlineData("/api/mouse", """{"op":"Move"}""", 400, "Unknown mouse operation")]
	[InlineData("/api/mouse", """{"op":"click","button":"Left"}""", 400, "Unknown mouse button")]
	[InlineData("/api/mouse", """{"op":"move","dx":1,"dy":1.5}""", 400, "dy must be a whole number")]
	[InlineData("/api/key", """{"key":"enter","times":21}""", 400, "times must be a whole number from 1 to 20")]
	[InlineData("/api/type", """{"text":""}""", 400, "text must be 1 to 500 characters")]
	[InlineData("/api/volume", """{"level":-0.01}""", 400, "level must be from 0 to 1")]
	[InlineData("/api/seek", """{"position":"1"}""", 400, "position must be a number")]
	[InlineData("/api/phone/battery", """{"percent":101}""", 400, "percent must be a whole number from 0 to 100")]
	[InlineData("/api/type", "[1]", 400, "Expected a JSON object")]
	[InlineData("/api/type", "{", 400, "Invalid JSON")]
	public void InvalidRequestsRetainTheirErrorAndDoNotCallTheHost(string path, string json, int status, string error)
	{
		var response = _handler.RouteRequest(Request(path, json));
		Assert.Equal(status, response.Status);
		Assert.Equal($$"""{"success":false,"data":null,"error":"{{error}}"}""", Encoding.UTF8.GetString(response.Body));
		Assert.Empty(_surface.Calls);
	}

	[Fact]
	public void PairAndPollReturnThePendingStateWithoutCallingTheSurface()
	{
		string code = _tickets.StartPairing();
		var pair = Data(Request("/api/pair", JsonSerializer.Serialize(new { code })) with { Authorization = "" });
		string? ticket = pair.GetProperty("ticket").GetString();
		Assert.False(string.IsNullOrEmpty(ticket));
		Assert.Equal("Test PC", pair.GetProperty("pc").GetString());
		Assert.Equal("none", pair.GetProperty("licence").GetProperty("state").GetString());
		var poll = Data(Request("/api/pair/poll", JsonSerializer.Serialize(new { ticket })) with { Authorization = "" });
		Assert.Equal("waiting", poll.GetProperty("state").GetString());
		Assert.Equal(JsonValueKind.Null, poll.GetProperty("token").ValueKind);
		Assert.Empty(_surface.Calls);
	}

	[Fact]
	public void PairingWindowResetsAfterOneMinute()
	{
		var request = Request("/api/pair") with { Authorization = "" };
		for (int attempt = 0; attempt < 10; attempt++)
			Assert.Equal(400, _handler.RouteRequest(request).Status);
		Assert.Equal(429, _handler.RouteRequest(request).Status);
		_now = _now.AddMinutes(1);
		Assert.Equal(400, _handler.RouteRequest(request).Status);
	}

	[Fact]
	public void RequestChecksKeepTheirOrderAndByteLimit()
	{
		var request = Request("/api/type") with { Authorization = "", ContentType = "text/plain" };
		Assert.Equal(403, _handler.RouteRequest(request with { Host = "elsewhere", Method = "PUT" }).Status);
		Assert.Equal(405, _handler.RouteRequest(request with { Method = "PUT" }).Status);
		Assert.Equal(413, _handler.RouteRequest(request with { Body = new byte[4097] }).Status);
		Assert.Equal(401, _handler.RouteRequest(request with { Body = new byte[4096] }).Status);
		Assert.Equal(415, _handler.RouteRequest(request with { Authorization = _authorization }).Status);
		Assert.Empty(_surface.Calls);
	}

	[Fact]
	public void DeckReturnsOneIdPerActionWithUserActionsFirst()
	{
		var actions = Data(Request("/api/deck", method: "GET")).GetProperty("actions");
		Assert.Equal(_surface.DeckActions.Concat(DeckActionKeyMap.BuiltInActions).Select(action => action.Id),
			actions.EnumerateArray().Select(action => action.GetProperty("id").GetString()));
		var first = actions[0];
		Assert.Single(first.EnumerateObject(), property => property.Name == "id");
		Assert.Equal("One", first.GetProperty("label").GetString());
		Assert.Equal("apps", first.GetProperty("group").GetString());
		Assert.Equal("one", first.GetProperty("icon").GetString());
		Assert.False(first.GetProperty("confirm").GetBoolean());
	}

	[Fact]
	public void AppChoicesExposeOneIdAndTheDisplayName()
	{
		var choices = Data(Request("/api/apps/choices", method: "GET")).GetProperty("choices");
		var choice = Assert.Single(choices.EnumerateArray());
		Assert.Single(choice.EnumerateObject(), property => property.Name == "id");
		Assert.Equal("choice:two", choice.GetProperty("id").GetString());
		Assert.Equal("Two", choice.GetProperty("name").GetString());
	}

	[Fact]
	public void GetPreservesStatusIconPrefixesAndFallbacks()
	{
		var request = Request("/api/status", method: "GET");
		Assert.False(Data(request).GetProperty("muted").GetBoolean());
		Assert.Equal("image/png", _handler.RouteRequest(request with { Path = "/api/icon/one" }).ContentType);
		Assert.Equal("image/png", _handler.RouteRequest(request with { Path = "/api/choice-icon/two" }).ContentType);
		Assert.Equal(404, _handler.RouteRequest(request with { Path = "/api/art" }).Status);
		Assert.Equal(401, _handler.RouteRequest(request with { Authorization = "" }).Status);
		var landing = _handler.RouteRequest(request with { Path = "/", Authorization = "" });
		Assert.Equal(404, landing.Status);
		Assert.Equal(DeckHttpHandler.LandingPageMessage, Encoding.UTF8.GetString(landing.Body));
	}

	[Fact]
	public void ShutdownReleasesOnlyButtonsStillPressed()
	{
		Data(Request("/api/mouse", """{"op":"press","button":"left"}"""));
		Data(Request("/api/mouse", """{"op":"press","button":"right"}"""));
		Data(Request("/api/mouse", """{"op":"release","button":"right"}"""));
		_handler.ReleaseHeldMouseButtons();
		Assert.Equal(["press left", "press right", "release right", "release left"], _surface.Calls);
	}

	[Fact]
	public void KnownHostErrorsReturnConflictAndUnexpectedErrorsReachTheExistingCallback()
	{
		var request = Request("/api/type", """{"text":"a"}""");
		var errors = new List<(string Path, Exception Error)>();
		_handler.RequestFailureHandler = (path, exception) => errors.Add((path, exception));
		_surface.TypingFailure = new AdminWindowException();
		Assert.Equal(409, _handler.RouteRequest(request).Status);
		Assert.Empty(errors);
		_surface.TypingFailure = new InvalidOperationException();
		Assert.Equal(500, _handler.RouteRequest(request).Status);
		Assert.Equal((request.Path, _surface.TypingFailure), Assert.Single(errors));
	}

	private sealed class RecordingSurface : IDeckSurfaceHost
	{
		public List<string> Calls { get; } = [];
		public Exception? TypingFailure { get; set; }
		public string HostName => "Test PC";
		public string AccentColor => "blue";
		public string Theme => "light";
		public IReadOnlyList<DeckAction> DeckActions => [new("app:one", "One", "apps", "one")];
		public DeckStatus GetDeckStatus() => DeckStatus.Empty;
		public IReadOnlyList<DeckAppChoice> GetAvailableAppChoices() => [new("choice:two", "Two")];
		public byte[]? GetAppIcon(string id) => id == "app:one" ? [1] : null;
		public byte[]? GetChoiceIcon(string id) => id == "choice:two" ? [2] : null;
		public byte[]? GetMediaArtwork() => null;
		public void PinApp(string id) => Calls.Add($"pin {id}");
		public void UnpinApp(string id) => Calls.Add($"unpin {id}");
		public void ExecuteCommand(string id) => Calls.Add($"execute {id}");
		public void MoveMouseBy(int x, int y) => Calls.Add($"move {x} {y}");
		public void ClickMouseButton(string button) => Calls.Add($"click {button}");
		public void PressMouseButton(string button) => Calls.Add($"press {button}");
		public void ReleaseMouseButton(string button) => Calls.Add($"release {button}");
		public void ScrollMouseWheel(int amount) => Calls.Add($"scroll {amount}");
		public void ScrollMouseHorizontal(int amount) => Calls.Add($"sidescroll {amount}");
		public void ZoomMouseWheel(int amount) => Calls.Add($"zoom {amount}");
		public void PressKey(string key, int times) => Calls.Add($"key {key} {times}");
		public void SetOutputVolume(double value) => Calls.Add($"volume {value}");
		public void SeekPlayback(double value) => Calls.Add($"seek {value}");
		public void SetPhoneBattery(int percent, bool charging, string name) => Calls.Add($"battery {percent} {charging} {name}");
		public void TypeText(string text)
		{
			if (TypingFailure is not null)
				throw TypingFailure;
			Calls.Add($"type {text}");
		}
	}
}
