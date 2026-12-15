using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckTicketStore
{
	public sealed record DeckTicketStoreValue
	{
		public string Id { get; set; }

		public DeckPendingPhone Phone { get; set; }

		public DateTimeOffset Asked { get; set; }

		public bool? Allowed { get; set; }

		public DeckTicketStoreValue(string id, DeckPendingPhone phone, DateTimeOffset asked, bool? allowed = null)
		{
			this.Id = id;
			this.Phone = phone;
			this.Asked = asked;
			this.Allowed = allowed;

		}

		public void Deconstruct(out string ticketId, out DeckPendingPhone phone, out DateTimeOffset asked, out bool? allowed)
		{
			ticketId = Id;
			phone = Phone;
			asked = Asked;
			allowed = Allowed;
		}
	}

	private readonly Func<DateTimeOffset> _clock;

	public static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(2L);

	public static readonly TimeSpan ApprovalLifetime = TimeSpan.FromMinutes(2L);

	private const int _tokenByteCount = 32;

	private const int _pairingCodeLimit = 1000000;

	private readonly object _gate;

	private IReadOnlyList<DeckDevice> _devices;

	private string? _pendingToken;

	private string? _pairingCode;

	private DateTimeOffset _expiresAt;

	private DeckTicketStoreValue? _pendingApproval;

	public event Action? Changed;

	public string? CurrentPairingCode
	{
		get
		{
			lock (_gate)
			{
				return _pendingToken is not null && _clock() < _expiresAt ? _pairingCode : null;
			}
		}
	}

	public DeckPendingPhone? PhoneAwaitingApproval
	{
		get
		{
			lock (_gate)
			{
				return _pendingApproval is { Allowed: null } pending && _clock() - pending.Asked < ApprovalLifetime
					? pending.Phone : null;
			}
		}
	}

	public DeckTicketStore(Func<DateTimeOffset> clock, IEnumerable<DeckDevice>? devices = null)
	{
		_clock = clock;
		_gate = new object();
		List<DeckDevice> list = new List<DeckDevice>();
		list.AddRange(devices ?? Array.Empty<DeckDevice>());
		_devices = list.AsReadOnly();

	}

	public IReadOnlyList<DeckDevice> GetPairedDevices()
	{
		lock (_gate)
		{
			return _devices;
		}
	}

	public bool IsPairingActive()
	{
		lock (_gate)
		{
			return _pendingToken is not null && _clock() < _expiresAt;
		}
	}

	public string StartPairing()
	{
		string result = NewToken();
		lock (_gate)
		{
			_pendingToken = result;
			_pairingCode = RandomNumberGenerator.GetInt32(1000000).ToString("D6", CultureInfo.InvariantCulture);
			_expiresAt = _clock() + PairingLifetime;
		}
		Changed?.Invoke();
		return result;
	}

	public void CancelPairing()
	{
		lock (_gate)
		{
			_pendingToken = null;
			_pairingCode = null;
			if (_pendingApproval is { Allowed: null } pending)
			{
				_pendingApproval = pending with { Allowed = false };
			}
		}
		Changed?.Invoke();
	}

	public string? TryConfirmPairing(string code, string phoneName, string platform)
	{
		string ticket;
		lock (_gate)
		{
			if (_pendingToken is not string token || _pairingCode is not string pairingCode || _clock() >= _expiresAt)
			{
				return null;
			}

			// Evaluate both fixed-time comparisons even when the first one matches.
			bool matches = FixedTimeEquals(code, token) | FixedTimeEquals(code, pairingCode);
			if (!matches)
			{
				return null;
			}
			_pendingToken = null;
			_pairingCode = null;
			ticket = NewToken();
			_pendingApproval = new DeckTicketStoreValue(ticket, new DeckPendingPhone(phoneName, platform), _clock());
		}
		Changed?.Invoke();
		return ticket;
	}

	public void Approve(bool approved)
	{
		lock (_gate)
		{
			if (_pendingApproval is not { Allowed: null } pending)
			{
				return;
			}
			_pendingApproval = pending with { Allowed = approved };
		}
		Changed?.Invoke();
	}

	public DeckPoll Poll(string token)
	{
		DeckPoll result;
		lock (_gate)
		{
			var pending = _pendingApproval;
			if (pending is null || !FixedTimeEquals(token, pending.Id))
			{
				return new DeckPoll(DeckPollState.Expired);
			}
			if (pending.Allowed is null && _clock() - pending.Asked >= ApprovalLifetime)
			{
				_pendingApproval = null;
				return new DeckPoll(DeckPollState.Expired);
			}
			if (pending.Allowed is null)
			{
				return new DeckPoll(DeckPollState.Waiting);
			}
			_pendingApproval = null;
			if (pending.Allowed == false)
			{
				return new DeckPoll(DeckPollState.Refused);
			}
			string text = NewToken();
			DeckDevice deckDevice = new DeckDevice(NewToken().Substring(0, 12), pending.Phone.Name, HashToken(text), _clock(), _clock());
			IReadOnlyList<DeckDevice> existingDevices = _devices;
			int nextIndex = 0;
			DeckDevice[] updatedDevices = new DeckDevice[1 + existingDevices.Count];
			foreach (DeckDevice item in existingDevices)
			{
				updatedDevices[nextIndex++] = item;
			}
			updatedDevices[nextIndex] = deckDevice;
			_devices = Array.AsReadOnly(updatedDevices);
			result = new DeckPoll(DeckPollState.Approved, text);
		}
		Changed?.Invoke();
		return result;
	}

	public DeckDevice? Authenticate(string? token)
	{
		if (string.IsNullOrEmpty(token))
		{
			return null;
		}
		byte[] bytes = Encoding.ASCII.GetBytes(HashToken(token));
		lock (_gate)
		{
			DeckDevice? deckDevice2 = null;
			foreach (DeckDevice item in _devices)
			{
				if (CryptographicOperations.FixedTimeEquals(bytes, Encoding.ASCII.GetBytes(item.TokenHash)))
				{
					deckDevice2 = item;
				}
			}
			if (deckDevice2 is null)
			{
				return null;
			}
			DeckDevice deckDevice3 = deckDevice2 with
			{
				LastSeen = _clock()
			};
			List<DeckDevice> list = new List<DeckDevice>();
			list.AddRange(_devices.Select((DeckDevice deckDevice) => ((object)deckDevice != deckDevice2) ? deckDevice : deckDevice3));
			_devices = list.AsReadOnly();
			return deckDevice3;
		}
	}

	public void RemoveDevice(string deviceId)
	{
		lock (_gate)
		{
			List<DeckDevice> list = new List<DeckDevice>();
			list.AddRange(_devices.Where((DeckDevice deckDevice) => deckDevice.Id != deviceId));
			_devices = list.AsReadOnly();
		}
		Changed?.Invoke();
	}

	private static string NewToken()
	{
		return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_')
			.TrimEnd('=');
	}

	private static string HashToken(string token)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
	}

	private static bool FixedTimeEquals(string left, string right)
	{
		return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
	}
}
