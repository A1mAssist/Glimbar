using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckHttpHandler
{
	private sealed class RequestValidationException(string message) : Exception(message);

	public sealed record Reply<T>
	{
		public Reply(bool Success, T Data, string? Error)
		{
			this.Success = Success;
			this.Data = Data;
			this.Error = Error;
		}

		public bool Success { get; set; }
		public T Data { get; set; }
		public string? Error { get; set; }
	}

	public const int MaxRequestBodyBytes = 4096;
	public const int MaxMouseMoveDelta = 2000;
	public const int MaxScrollAmount = 50;
	public const int MaxZoomDelta = 10;
	public const int MaxPcNameLength = 500;
	public const int MaxPairAttemptsPerMinute = 10;
	private const int MaxPhoneNameLength = 60;
	private const int MaxTrackedAddresses = 256;

	public const string SecurityHeaders = "Content-Security-Policy: default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n";

	public const string LandingPageMessage = "Open a compatible Deck app on your phone and scan the pairing code.";

	private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
	private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 8 };

	private readonly IDeckSurfaceHost _surfaceHost;
	private readonly DeckTicketStore _ticketStore;
	private readonly Func<IReadOnlySet<string>> _allowedAddresses;
	private readonly byte[] _landingPage;
	private readonly Func<DateTimeOffset> _clock;
	private readonly DeckPollDispatcher _buttonReleases;
	private readonly Func<DeckLicenceReport>? _licenceProvider;
	private readonly Dictionary<string, (DateTimeOffset Start, int Count)> _pairAttempts = new(StringComparer.Ordinal);

	public DeckHttpHandler(IDeckSurfaceHost surfaceHost, DeckTicketStore ticketStore,
		Func<IReadOnlySet<string>> allowedAddresses, string landingPageHtml, Func<DateTimeOffset> clock,
		Func<TimeSpan, Action, IDisposable> schedulePoll, Func<DeckLicenceReport>? licence = null)
	{
		_surfaceHost = surfaceHost;
		_ticketStore = ticketStore;
		_allowedAddresses = allowedAddresses;
		_landingPage = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(landingPageHtml) ? LandingPageMessage : landingPageHtml);
		_clock = clock;
		_buttonReleases = new DeckPollDispatcher(surfaceHost.ReleaseMouseButton, schedulePoll);
		_licenceProvider = licence;
	}

	public event Action? RequestAuthorized;
	public Action<string, Exception>? RequestFailed { get; set; }
	public void ReleasePressedButtons() => _buttonReleases.DispatchPendingTargets();

	// Existing host and server entry points.
	public Action<string, Exception>? RequestFailureHandler
	{
		get => RequestFailed;
		set => RequestFailed = value;
	}

	public void ReleaseHeldMouseButtons() => ReleasePressedButtons();

	public DeckResponse RouteRequest(DeckRequest request)
	{
		if (!_allowedAddresses().Contains(request.Host))
			return ErrorResponse(403, "Forbidden");

		return request.Method switch
		{
			"GET" => HandleGet(request),
			"POST" => HandlePost(request),
			_ => ErrorResponse(405, "Not allowed")
		};
	}

	private DeckResponse HandleGet(DeckRequest request)
	{
		const string iconPrefix = "/api/icon/";
		const string choiceIconPrefix = "/api/choice-icon/";
		if (!request.Path.StartsWith("/api/", StringComparison.Ordinal))
			return new DeckResponse(404, "text/plain; charset=utf-8", _landingPage, "no-store");
		if (!Authorize(request))
			return ErrorResponse(401, "Unauthorized");

		return request.Path switch
		{
			"/api/deck" => GetDeck(),
			"/api/status" => SuccessResponse(_surfaceHost.GetDeckStatus()),
			"/api/art" => BinaryResponse(_surfaceHost.GetMediaArtwork(), "image/jpeg"),
			"/api/apps/choices" => GetAppChoices(),
			var path when path.StartsWith(iconPrefix, StringComparison.Ordinal) =>
				BinaryResponse(_surfaceHost.GetAppIcon(DeckActionKeyMap.ApplicationPrefix + path[iconPrefix.Length..]), "image/png"),
			var path when path.StartsWith(choiceIconPrefix, StringComparison.Ordinal) =>
				BinaryResponse(_surfaceHost.GetChoiceIcon(DeckActionKeyMap.ChoicePrefix + path[choiceIconPrefix.Length..]), "image/png"),
			_ => ErrorResponse(404, "Not found")
		};
	}

	// Both recovered records expose id and Id. Emit the protocol's single id from the same property used for commands.
	private DeckResponse GetAppChoices() => SuccessResponse(new
	{
		choices = _surfaceHost.GetAvailableAppChoices().Select(choice => new { choice.Id, choice.Name })
	});

	private DeckResponse GetDeck() => SuccessResponse(new
	{
		pc = _surfaceHost.HostName,
		accent = _surfaceHost.AccentColor,
		look = _surfaceHost.Theme,
		actions = _surfaceHost.DeckActions.Concat(DeckActionKeyMap.BuiltInActions)
			.Select(action => new { action.Id, action.Label, action.Group, action.Icon, action.Confirm }).ToArray(),
		licence = GetLicencePayload(),
		wake = _surfaceHost.WakeOnLanInfo
	});

	private DeckResponse HandlePost(DeckRequest request)
	{
		if (request.Body.Length > MaxRequestBodyBytes)
			return ErrorResponse(413, "Too large");
		if (!request.Path.StartsWith("/api/pair", StringComparison.Ordinal) && !Authorize(request))
			return ErrorResponse(401, "Unauthorized");
		if (!IsJsonContentType(request.ContentType))
			return ErrorResponse(415, "Expected JSON");

		try
		{
			using var document = JsonDocument.Parse(request.Body, DocumentOptions);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
				return ErrorResponse(400, "Expected a JSON object");

			return request.Path switch
			{
				"/api/pair" => HandlePair(root, request),
				"/api/pair/poll" => HandlePoll(root),
				"/api/action" => HandleAction(root),
				"/api/apps/add" => HandleAddApp(root),
				"/api/apps/remove" => HandleRemoveApp(root),
				"/api/mouse" => HandleMouse(root),
				"/api/type" => HandleTextInput(root),
				"/api/key" => HandleKeyPress(root),
				"/api/volume" => HandleUnitInterval(root, "level", _surfaceHost.SetOutputVolume),
				"/api/seek" => HandleUnitInterval(root, "position", _surfaceHost.SeekPlayback),
				"/api/phone/battery" => HandlePhoneBattery(root),
				_ => ErrorResponse(404, "Not found")
			};
		}
		catch (JsonException)
		{
			return ErrorResponse(400, "Invalid JSON");
		}
		catch (AdminWindowException exception)
		{
			return ErrorResponse(409, exception.Message);
		}
		catch (RequestValidationException exception)
		{
			return ErrorResponse(400, exception.Message);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			RequestFailed?.Invoke(request.Path, exception);
			return ErrorResponse(500, "That didn't work on the PC");
		}
	}

	private bool Authorize(DeckRequest request)
	{
		const string prefix = "Bearer ";
		if (!request.Authorization.StartsWith(prefix, StringComparison.Ordinal)
			|| _ticketStore.Authenticate(request.Authorization[prefix.Length..]) is null)
			return false;

		RequestAuthorized?.Invoke();
		return true;
	}

	private DeckResponse HandlePair(JsonElement root, DeckRequest request)
	{
		if (!TryReservePairAttempt(request.Address))
			return ErrorResponse(429, "Too many tries. Wait a minute.");

		string code = GetRequiredString(root, "code");
		string? ticket = _ticketStore.TryConfirmPairing(code, DetectClientPlatform(request.UserAgent), request.Address);
		if (ticket is null)
			return ErrorResponse(403, "That code did not work. Check it, or show a new one on your PC.");

		return SuccessResponse(new { ticket, pc = _surfaceHost.HostName, licence = GetLicencePayload() });
	}

	private bool TryReservePairAttempt(string clientAddress)
	{
		var now = _clock();
		lock (_pairAttempts)
		{
			if (_pairAttempts.Count > MaxTrackedAddresses)
				_pairAttempts.Clear();

			var (start, count) = _pairAttempts.GetValueOrDefault(clientAddress);
			if (now - start >= TimeSpan.FromMinutes(1))
			{
				start = now;
				count = 0;
			}
			_pairAttempts[clientAddress] = (start, count + 1);
			return count < MaxPairAttemptsPerMinute;
		}
	}

	private object? GetLicencePayload()
	{
		var licence = _licenceProvider?.Invoke();
		if (licence is null)
			return null;

		return new { state = licence.State.ToString().ToLowerInvariant(), pass = licence.Pass, bind = licence.Bind };
	}

	private DeckResponse HandlePoll(JsonElement root)
	{
		var poll = _ticketStore.Poll(GetRequiredString(root, "ticket"));
		return SuccessResponse(new { state = poll.State.ToString().ToLowerInvariant(), token = poll.Token });
	}

	public static string DetectClientPlatform(string userAgent)
	{
		if (userAgent.Contains("iPhone", StringComparison.Ordinal))
			return userAgent.Contains("Safari", StringComparison.Ordinal) ? "iPhone" : "iPhone app";
		if (userAgent.Contains("iPad", StringComparison.Ordinal))
			return "iPad";
		return userAgent.Contains("Android", StringComparison.Ordinal) ? "Android phone" : "Phone";
	}

	private DeckResponse HandleAction(JsonElement root)
	{
		string id = GetRequiredString(root, "id");
		if (!DeckActionKeyMap.BuiltInActions.Concat(_surfaceHost.DeckActions).Any(action => action.Id == id))
			return ErrorResponse(404, "Unknown action");

		_surfaceHost.ExecuteCommand(id);
		return SuccessResponse();
	}

	private DeckResponse HandleAddApp(JsonElement root)
	{
		string id = GetRequiredString(root, "id");
		if (!_surfaceHost.GetAvailableAppChoices().Any(choice => choice.Id == id))
			return ErrorResponse(404, "Unknown app");
		if (_surfaceHost.DeckActions.Count >= DeckActionKeyMap.MaxActionCount)
			return ErrorResponse(400, "The deck is full. Remove an app first.");

		_surfaceHost.PinApp(id);
		return SuccessResponse();
	}

	private DeckResponse HandleRemoveApp(JsonElement root)
	{
		string id = GetRequiredString(root, "id");
		if (!_surfaceHost.DeckActions.Any(action => action.Id == id))
			return ErrorResponse(404, "Unknown app");

		_surfaceHost.UnpinApp(id);
		return SuccessResponse();
	}

	private DeckResponse HandleMouse(JsonElement root)
	{
		lock (_buttonReleases.InputGate)
			return ApplyMouseInput(root);
	}

	private DeckResponse ApplyMouseInput(JsonElement root)
	{
		switch (GetString(root, "op"))
		{
			case "move":
				_surfaceHost.MoveMouseBy(ReadDelta(root, "dx", MaxMouseMoveDelta), ReadDelta(root, "dy", MaxMouseMoveDelta));
				_buttonReleases.RestartTimerIfPending();
				break;
			case "click":
				_surfaceHost.ClickMouseButton(GetMouseButton(root));
				break;
			case "press":
				string pressed = GetMouseButton(root);
				_surfaceHost.PressMouseButton(pressed);
				_buttonReleases.Refresh(pressed);
				break;
			case "release":
				string released = GetMouseButton(root);
				_surfaceHost.ReleaseMouseButton(released);
				_buttonReleases.Flush(released);
				break;
			case "scroll":
				_surfaceHost.ScrollMouseWheel(ReadDelta(root, "amount", MaxScrollAmount));
				break;
			case "sidescroll":
				_surfaceHost.ScrollMouseHorizontal(ReadDelta(root, "amount", MaxScrollAmount));
				break;
			case "zoom":
				_surfaceHost.ZoomMouseWheel(ReadDelta(root, "amount", MaxZoomDelta));
				break;
			default:
				return ErrorResponse(400, "Unknown mouse operation");
		}
		return SuccessResponse();
	}

	private static int ReadDelta(JsonElement root, string propertyName, int limit)
	{
		if (!root.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Number
			|| !value.TryGetInt32(out int delta))
			throw new RequestValidationException(propertyName + " must be a whole number");
		return Math.Clamp(delta, -limit, limit);
	}

	private static string GetMouseButton(JsonElement root)
	{
		string? button = GetString(root, "button");
		if (button is not ("left" or "right" or "middle"))
			throw new RequestValidationException("Unknown mouse button");
		return button;
	}

	private DeckResponse HandleTextInput(JsonElement root)
	{
		string? text = GetString(root, "text");
		if (text is null || text.Length is < 1 or > MaxPcNameLength)
			return ErrorResponse(400, $"text must be 1 to {MaxPcNameLength} characters");

		_surfaceHost.TypeText(text);
		return SuccessResponse();
	}

	private DeckResponse HandleKeyPress(JsonElement root)
	{
		string? key = GetString(root, "key");
		if (key is null || KeyboardKeyMap.TryGetKeyCode(key) is null)
			return ErrorResponse(400, "key must be one of: " + string.Join(", ", KeyboardKeyMap.SupportedKeyNames));

		int times = 1;
		if (root.TryGetProperty("times", out var value) && (value.ValueKind != JsonValueKind.Number
			|| !value.TryGetInt32(out times) || times is < 1 or > KeyboardKeyMap.MaxKeyRepeatCount))
			return ErrorResponse(400, $"times must be a whole number from 1 to {KeyboardKeyMap.MaxKeyRepeatCount}");

		_surfaceHost.PressKey(key, times);
		return SuccessResponse();
	}

	private DeckResponse HandlePhoneBattery(JsonElement root)
	{
		if (!root.TryGetProperty("percent", out var value) || value.ValueKind != JsonValueKind.Number
			|| !value.TryGetInt32(out int percent) || percent is < 0 or > 100)
			return ErrorResponse(400, "percent must be a whole number from 0 to 100");

		bool charging = root.TryGetProperty("charging", out var chargingValue) && chargingValue.ValueKind == JsonValueKind.True;
		string name = (GetString(root, "name") ?? "").Trim();
		if (name.Length > MaxPhoneNameLength)
			name = name[..MaxPhoneNameLength];

		_surfaceHost.SetPhoneBattery(percent, charging, name);
		return SuccessResponse();
	}

	private static DeckResponse HandleUnitInterval(JsonElement root, string propertyName, Action<double> apply)
	{
		if (!root.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Number)
			return ErrorResponse(400, propertyName + " must be a number");

		double fraction = value.GetDouble();
		if (double.IsNaN(fraction) || fraction is < 0 or > 1)
			return ErrorResponse(400, propertyName + " must be from 0 to 1");

		apply(fraction);
		return SuccessResponse();
	}

	private static string GetRequiredString(JsonElement root, string propertyName) =>
		GetString(root, propertyName) ?? throw new RequestValidationException(propertyName + " must be a string");

	private static string? GetString(JsonElement root, string propertyName)
	{
		if (!root.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String)
			return null;
		try
		{
			return value.GetString();
		}
		catch (InvalidOperationException)
		{
			return "";
		}
	}

	private static bool IsJsonContentType(string contentType) =>
		contentType.Split(';', 2)[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);

	private static DeckResponse BinaryResponse(byte[]? bytes, string contentType) => bytes is null
		? ErrorResponse(404, "Not found")
		: new DeckResponse(200, contentType, bytes, "no-store");

	private static DeckResponse SuccessResponse() => SuccessResponse<object?>(null);

	private static DeckResponse SuccessResponse<T>(T data) =>
		JsonResponse(200, new Reply<T>(true, data, null));

	private static DeckResponse ErrorResponse(int statusCode, string message) =>
		JsonResponse(statusCode, new Reply<object?>(false, null, message));

	private static DeckResponse JsonResponse<T>(int statusCode, Reply<T> reply) =>
		new(statusCode, "application/json", JsonSerializer.SerializeToUtf8Bytes(reply, JsonOptions), "no-store");
}
