using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Deck;
using Glimbar.Platform.Windows;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.UiSupport;

namespace Glimbar.Services.Integrations;

internal sealed class DeckHostServer : IDisposable
{
	public sealed record StoredDeckSettings(int Port = 0, IReadOnlyList<DeckDevice>? Devices = null, string? Pass = null)
	{
		public int Port { get; set; } = Port;

		public IReadOnlyList<DeckDevice>? Devices { get; set; } = Devices;

		public string? Pass { get; set; } = Pass;

		public override string ToString()
		{
			StringBuilder stringBuilder = new StringBuilder();
			stringBuilder.Append("Stored");
			stringBuilder.Append(" { ");
			if (PrintMembers(stringBuilder))
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append('}');
			return stringBuilder.ToString();
		}

		private bool PrintMembers(StringBuilder builder)
		{
			RuntimeHelpers.EnsureSufficientExecutionStack();
			builder.Append("Port = ");
			builder.Append(Port.ToString());
			builder.Append(", Devices = ");
			builder.Append(Devices);
			builder.Append(", Pass = ");
			builder.Append((object?)Pass);
			return true;
		}
	}

	private const int MinPort = 49152;

	private const int MaxPort = 65000;

	private static readonly TimeSpan AddressCheckInterval = TimeSpan.FromSeconds(5L);

	private const long RecentActivityWindowMs = 5000L;

	private readonly object _stateLock = new object();

	private DeckTicketStore? _ticketStore;

	private DeckHttpServer? _server;

	private X509Certificate2? _serverCertificate;

	private IDeckSurfaceHost? _surfaceHost;

	private IPAddress? _listenAddress;

	private int _port;

	private volatile DeckState _state;

	private volatile bool[][] _pairingQrModules = Array.Empty<bool[]>();

	private long _lastRequestTicks = -4611686018427387904L;

	private DateTimeOffset _lastAddressCheck;

	private int _addressCheckInProgress;

	private (IPAddress For, DeckWake? Wake)? _wakeCache;

	public event Action? StateChanged;

	private readonly object _logLock = new object();

	private LogKindStat _failureLog = LogKindStat.Create(10.0);

	internal IDeckPassStore? PassStore { get; init; }

	private static readonly TimeSpan LicenceCheckTimeout = TimeSpan.FromSeconds(45L);

	private static readonly TimeSpan[] LicenceRetryDelays = new TimeSpan[4]
	{
		TimeSpan.FromMinutes(1L),
		TimeSpan.FromMinutes(2L),
		TimeSpan.FromMinutes(5L),
		TimeSpan.FromMinutes(15L)
	};

	private static readonly TimeSpan SignInOrRefusalRetryInterval = TimeSpan.FromMinutes(30L);

	private static readonly TimeSpan LicenceRefreshInterval = TimeSpan.FromHours(12);

	private const long LicenceCheckCooldownMs = 10000L;

	private readonly object _licenceLock = new object();

	private ECDsa? _identityKey;

	private string? _identityPublicKey;

	private string? _certificateBindingSignature;

	private volatile DeckLicenceReport _licenceReport = DeckLicenceReport.Default;

	private volatile DeckLicenceState _licenceFailureState;

	private string? _savedPass;

	private bool _passInitialized;

	private Timer? _licenceCheckTimer;

	private int _licenceCheckInProgress;

	private int _licenceRetryIndex;

	private int _consecutiveRefusals;

	private long _lastLicenceCheckTicks = -4611686018427387904L;

	private Func<string, CancellationToken, Task<string?>>? _customerKeyProvider;

	public string? CurrentPairingCode
	{
		get
		{
			if (GetPairingQrModules().Length == 0)
			{
				return null;
			}
			return _ticketStore?.CurrentPairingCode;
		}
	}

	public DeckPendingPhone? PhoneAwaitingApproval => _ticketStore?.PhoneAwaitingApproval;

	public DeckWake? WakeInfo
	{
		get
		{
			IPAddress? listenAddress = _listenAddress;
			if (listenAddress == null)
			{
				return null;
			}
			if (_wakeCache is { } cached && cached.For.Equals(listenAddress))
			{
				return cached.Wake;
			}
			DeckWake? wakeInfo = ResolveWakeInfo(listenAddress);
			_wakeCache = (listenAddress, wakeInfo);
			return wakeInfo;
		}
	}

	public Func<string, CancellationToken, Task<string?>>? CustomerKeyProvider
	{
		get
		{
			return _customerKeyProvider;
		}
		set
		{
			_customerKeyProvider = value;
		}
	}

	private static string GetDeckSettingsPath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "deck.json");
	}

	private static string GetDeckCertificatePath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "deck-certificate.bin");
	}

	public DeckState DeckState => _state;

	public bool[][] GetPairingQrModules()
	{
		DeckTicketStore? ticketStore = _ticketStore;
		if (ticketStore == null || !ticketStore.IsPairingActive())
		{
			return Array.Empty<bool[]>();
		}
		return _pairingQrModules;
	}

	public IReadOnlyList<DeckDevice> GetPairedDevices()
	{
		return _ticketStore?.GetPairedDevices() ?? Array.Empty<DeckDevice>();
	}

	private static DeckWake? ResolveWakeInfo(IPAddress localAddress)
	{
		try
		{
			NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
			foreach (NetworkInterface networkInterface in allNetworkInterfaces)
			{
				foreach (UnicastIPAddressInformation unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
				{
					if (unicastAddress.Address.Equals(localAddress))
					{
						return DeckWake.TryCreateFromNetworkAddress(networkInterface.GetPhysicalAddress().GetAddressBytes(), localAddress, unicastAddress.IPv4Mask);
					}
				}
			}
		}
		catch (NetworkInformationException exception)
		{
			AppLogger.Log("PC Deck: the network card could not be read for waking: " + exception.Message);
		}
		return null;
	}

	public bool HasRecentActivity()
	{
		if (_state == DeckState.On)
		{
			return Environment.TickCount64 - Interlocked.Read(in _lastRequestTicks) < 5000;
		}
		return false;
	}

	private void LogRequestFailure(string operation, Exception error)
	{
		string? logLine;
		lock (_logLock)
		{
			(_failureLog, logLine) = _failureLog.AppendLine(operation + error.Message, "PC Deck: " + operation + " failed: " + error.Message, (double)Environment.TickCount64 / 1000.0);
		}
		if (logLine != null)
		{
			AppLogger.Log(logLine);
		}
	}

	public void Start(IDeckSurfaceHost surfaceHost)
	{
		lock (_stateLock)
		{
			DeckState deckState = _state;
			if ((uint)(deckState - 1) <= 1u)
			{
				return;
			}
			_state = DeckState.Starting;
			_surfaceHost = surfaceHost;
		}
		StateChanged?.Invoke();
		Task.Run(() =>
		{
			StartServer(surfaceHost);
		});
	}

	private void StartServer(IDeckSurfaceHost surfaceHost)
	{
		try
		{
			IPAddress? iPAddress = PhoneShareServer.GetLocalNetworkAddress();
			if (iPAddress == null)
			{
				SetStartupResult(DeckState.NoNetwork);
				return;
			}
			if (PhoneShareServer.IsPublicNetworkAddress(iPAddress))
			{
				SetStartupResult(DeckState.PublicNetwork);
				return;
			}
			StoredDeckSettings storedSettings = ParseStoredDeckSettings();
			DeckTicketStore? ticketStore = _ticketStore;
			if (ticketStore == null)
			{
				ticketStore = new DeckTicketStore(() => DateTimeOffset.UtcNow, storedSettings.Devices);
				ticketStore.Changed += OnTicketStoreChanged;
				_ticketStore = ticketStore;
			}
			X509Certificate2 x509Certificate = LoadOrCreateServerCertificate(iPAddress);
			InitializeDeckLicence(storedSettings.Pass, x509Certificate);
			string text = GlimbarLocalization.Translate(DeckHttpHandler.LandingPageMessage);
			DeckHttpHandler requestHandler = new DeckHttpHandler(surfaceHost, ticketStore, GetAllowedHosts, text, () => DateTimeOffset.UtcNow, (TimeSpan dueTime, Action action) => new Timer(delegate
			{
				action();
			}, null, dueTime, Timeout.InfiniteTimeSpan), GetClientLicenceReport);
			requestHandler.RequestFailureHandler = LogRequestFailure;
			requestHandler.RequestAuthorized += () =>
			{
				Interlocked.Exchange(ref _lastRequestTicks, Environment.TickCount64);
			};
			DeckHttpServer httpServer = new DeckHttpServer(requestHandler, x509Certificate, AppLogger.Log);
			int value = StartOnAvailablePort(httpServer, iPAddress, storedSettings.Port);
			lock (_stateLock)
			{
				if (_state != DeckState.Starting)
				{
					httpServer.Dispose();
					x509Certificate.Dispose();
					return;
				}
				_server = httpServer;
				_serverCertificate = x509Certificate;
				_listenAddress = iPAddress;
				_port = value;
				_state = DeckState.On;
			}
			SaveDeckSettings();
			AppLogger.Log($"PC Deck on {iPAddress}:{value}");
			StartLicenceChecks();
			if (ticketStore.GetPairedDevices().Count == 0)
			{
				StartPairing();
			}
			else
			{
				StateChanged?.Invoke();
			}
		}
		catch (Exception exception) when (exception is IOException || exception is SocketException || exception is CryptographicException || exception is UnauthorizedAccessException || exception is InvalidOperationException)
		{
			AppLogger.Log("PC Deck could not start: " + exception.Message);
			SetStartupResult(DeckState.Failed);
		}
	}

	private void SetStartupResult(DeckState state)
	{
		lock (_stateLock)
		{
			if (_state != DeckState.Starting)
			{
				return;
			}
			_state = state;
		}
		StateChanged?.Invoke();
	}

	private static int StartOnAvailablePort(DeckHttpServer server, IPAddress localAddress, int preferredPort)
	{
		if (preferredPort >= 49152 && preferredPort <= 65000)
		{
			try
			{
				server.Start(localAddress, preferredPort);
				return server.Port;
			}
			catch (SocketException exception)
			{
				AppLogger.Log($"PC Deck: port {preferredPort} is taken ({exception.SocketErrorCode}), choosing another");
			}
		}
		for (int attempt = 0; ; attempt++)
		{
			try
			{
				server.Start(localAddress, RandomNumberGenerator.GetInt32(49152, 65000));
				return server.Port;
			}
			catch (SocketException) when (attempt < 8)
			{
				continue;
			}
		}
	}

	public void Stop()
	{
		DeckHttpServer? server;
		X509Certificate2? x509Certificate;
		lock (_stateLock)
		{
			if (_state == DeckState.Off)
			{
				return;
			}
			server = _server;
			x509Certificate = _serverCertificate;
			_server = null;
			_serverCertificate = null;
			_listenAddress = null;
			_pairingQrModules = Array.Empty<bool[]>();
			_state = DeckState.Off;
		}
		CancelScheduledLicenceCheck();
		server?.Dispose();
		x509Certificate?.Dispose();
		_ticketStore?.CancelPairing();
		SaveDeckSettings();
		AppLogger.Log("PC Deck off");
		StateChanged?.Invoke();
	}

	public void StartPairing()
	{
		IPAddress? iPAddress;
		int value;
		lock (_stateLock)
		{
			iPAddress = _listenAddress;
			value = _port;
		}
		if (iPAddress != null)
		{
			DeckTicketStore? ticketStore = _ticketStore;
			if (ticketStore != null)
			{
				_pairingQrModules = PhoneShareServer.CreateQrModules($"https://{iPAddress}:{value}/#p={ticketStore.StartPairing()}");
				StateChanged?.Invoke();
			}
		}
	}

	public void CancelPairing()
	{
		_pairingQrModules = Array.Empty<bool[]>();
		_ticketStore?.CancelPairing();
		StateChanged?.Invoke();
	}

	public void RespondToPairingRequest(bool approved)
	{
		_ticketStore?.Approve(approved);
	}

	public void RemoveDevice(string deviceId)
	{
		_ticketStore?.RemoveDevice(deviceId);
	}

	public void CheckForAddressChange()
	{
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		if (_state != DeckState.On || utcNow - _lastAddressCheck < AddressCheckInterval)
		{
			return;
		}
		_lastAddressCheck = utcNow;
		if (Interlocked.Exchange(ref _addressCheckInProgress, 1) != 0)
		{
			return;
		}
		Task.Run(() =>
		{
			try
			{
				IPAddress? currentAddress = PhoneShareServer.GetLocalNetworkAddress();
				if (currentAddress != null && !currentAddress.Equals(_listenAddress))
				{
					IDeckSurfaceHost? surfaceHost = _surfaceHost;
					if (surfaceHost != null)
					{
						AppLogger.Log("PC Deck: the PC moved to another address");
						Stop();
						Start(surfaceHost);
					}
				}
			}
			finally
			{
				Volatile.Write(ref _addressCheckInProgress, 0);
			}
		});
	}

	private IReadOnlySet<string> GetAllowedHosts()
	{
		IPAddress? iPAddress = _listenAddress;
		if (iPAddress != null)
		{
			HashSet<string> hashSet = new HashSet<string>();
			hashSet.Add($"{iPAddress}:{_port}");
			return hashSet;
		}
		return new HashSet<string>();
	}

	private void OnTicketStoreChanged()
	{
		SaveDeckSettings();
		StateChanged?.Invoke();
	}

	private static StoredDeckSettings ParseStoredDeckSettings()
	{
		try
		{
			return File.Exists(GetDeckSettingsPath()) ? (JsonSerializer.Deserialize<StoredDeckSettings>(File.ReadAllText(GetDeckSettingsPath())) ?? new StoredDeckSettings()) : new StoredDeckSettings();
		}
		catch (Exception exception) when (exception is IOException || exception is JsonException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("PC Deck: its saved state could not be read, starting fresh: " + exception.Message);
			return new StoredDeckSettings();
		}
	}

	private void SaveDeckSettings()
	{
		try
		{
			Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
			lock (_stateLock)
			{
				StoredDeckSettings saved = _port != 0 && _passInitialized ? new StoredDeckSettings() : ParseStoredDeckSettings();
				int port = _port != 0 ? _port : saved.Port;
				var settings = new StoredDeckSettings(port, _ticketStore?.GetPairedDevices(), _passInitialized ? _savedPass : saved.Pass);
				File.WriteAllText(GetDeckSettingsPath(), JsonSerializer.Serialize(settings));
			}
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("PC Deck: its state could not be saved: " + exception.Message);
		}
	}

	private static X509Certificate2 LoadOrCreateServerCertificate(IPAddress address)
	{
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		byte[]? certificateBytes = null;
		try
		{
			if (File.Exists(GetDeckCertificatePath()))
			{
				X509Certificate2 x509Certificate = DeckCertificateFactory.LoadPfx(ProtectedData.Unprotect(File.ReadAllBytes(GetDeckCertificatePath()), null, DataProtectionScope.CurrentUser));
				if (DeckCertificateFactory.IsValidFor(x509Certificate, address, utcNow))
				{
					return x509Certificate;
				}
				using (x509Certificate)
				{
					certificateBytes = DeckCertificateFactory.CreatePfxFromCertificate(x509Certificate, address, Environment.MachineName, utcNow);
				}
			}
		}
		catch (Exception exception) when (exception is CryptographicException || exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("PC Deck: its certificate could not be read, making a new one: " + exception.Message);
		}
		certificateBytes ??= DeckCertificateFactory.CreatePfxForAddress(address, Environment.MachineName, utcNow);
		Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
		File.WriteAllBytes(GetDeckCertificatePath(), ProtectedData.Protect(certificateBytes, null, DataProtectionScope.CurrentUser));
		return DeckCertificateFactory.LoadPfx(certificateBytes);
	}

	public void Dispose()
	{
		Stop();
	}

	private static string GetDeckIdentityKeyPath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "deck-identity.bin");
	}

	public DeckLicenceState DeckLicenceState => _licenceReport.State;

	public DeckLicenceState LicenceFailureState
	{
		get
		{
			if (_state != DeckState.On)
			{
				return DeckLicenceState.None;
			}
			return _licenceFailureState;
		}
	}

	private bool HasCustomerKeyProvider()
	{
		return CustomerKeyProvider != null;
	}

	private DeckLicenceReport GetClientLicenceReport()
	{
		DeckLicenceReport currentReport = _licenceReport;
		DeckLicenceState deckLicenceState = currentReport.State;
		bool isFailureState = (uint)(deckLicenceState - 3) <= 2u;
		if (isFailureState && TryRequestLicenceCheck())
		{
			return new DeckLicenceReport(DeckLicenceState.Checking);
		}
		if (currentReport.Pass != null)
		{
			DeckLicenceReport boundReport = currentReport with { };
			boundReport.Bind = _certificateBindingSignature;
			return boundReport;
		}
		DeckLicenceReport unboundReport = currentReport with { };
		unboundReport.Bind = null;
		return unboundReport;
	}

	public void RetryLicenceCheckIfNeeded()
	{
		if (_licenceReport.State != DeckLicenceState.Ok)
		{
			TryRequestLicenceCheck();
		}
	}

	private bool TryRequestLicenceCheck()
	{
		if (_state != DeckState.On || !HasCustomerKeyProvider() || PassStore is null)
		{
			return false;
		}
		if (Environment.TickCount64 - Interlocked.Read(in _lastLicenceCheckTicks) < 10000)
		{
			return false;
		}
		if (Volatile.Read(in _licenceCheckInProgress) != 0)
		{
			return true;
		}
		Task.Run((Func<Task?>)CheckLicenceAsync);
		return true;
	}

	private void InitializeDeckLicence(string? savedPass, X509Certificate2 certificate)
	{
		lock (_licenceLock)
		{
			if (!_passInitialized)
			{
				_savedPass = savedPass;
			}
			_passInitialized = true;
			_certificateBindingSignature = null;
			if (!HasCustomerKeyProvider())
			{
				_licenceReport = DeckLicenceReport.Default;
				return;
			}
			try
			{
				if (_identityKey == null)
				{
					_identityKey = LoadOrCreateIdentityKey();
					_identityPublicKey = DeckPassTokenCodec.ExportPublicKey(_identityKey);
				}
				_certificateBindingSignature = DeckPassTokenCodec.SignPayload(_identityKey, DeckPassTokenCodec.CreateSigningKey(certificate));
			}
			catch (CryptographicException exception)
			{
				AppLogger.Log("PC Deck: the pass could not be bound to the certificate: " + exception.Message);
			}
			bool hasCurrentPass = _identityPublicKey != null && DeckPassTokenCodec.TryParseToken(_savedPass, out DeckPassInfo savedPassInfo) && savedPassInfo.Key == _identityPublicKey && savedPassInfo.ExpiresAt > DateTimeOffset.UtcNow;
			_licenceReport = (hasCurrentPass ? new DeckLicenceReport(DeckLicenceState.Ok, _savedPass) : new DeckLicenceReport(DeckLicenceState.Checking));
		}
	}

	private void StartLicenceChecks()
	{
		if (HasCustomerKeyProvider())
		{
			_licenceRetryIndex = 0;
			Task.Run((Func<Task?>)CheckLicenceAsync);
		}
	}

	private void CancelScheduledLicenceCheck()
	{
		Interlocked.Exchange(ref _licenceCheckTimer, null)?.Dispose();
	}

	private async Task CheckLicenceAsync()
	{
		Func<string, CancellationToken, Task<string?>>? func = CustomerKeyProvider;
		if (func == null)
		{
			return;
		}
		string? text = _identityPublicKey;
		if (text == null || Interlocked.Exchange(ref _licenceCheckInProgress, 1) != 0)
		{
			return;
		}
		DeckLicenceState deckLicenceState = DeckLicenceState.Offline;
		try
		{
			if (_licenceReport.State != DeckLicenceState.Ok)
			{
				_licenceReport = new DeckLicenceReport(DeckLicenceState.Checking);
			}
			using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(LicenceCheckTimeout);
			var validator = new DeckPassValidator(PassStore, func, static () => DateTimeOffset.UtcNow);
			DeckLicenceReport licenceReport = await validator.ValidateAsync(text, _savedPass, cancellationTokenSource.Token).ConfigureAwait(false);
			bool keepPreviousPassOnce = licenceReport.State == DeckLicenceState.Refused && _consecutiveRefusals++ == 0 && DeckPassTokenCodec.TryParseToken(_savedPass, out DeckPassInfo savedPassInfo) && savedPassInfo.Key == text && savedPassInfo.ExpiresAt > DateTimeOffset.UtcNow;
			if (licenceReport.State != DeckLicenceState.Refused)
			{
				_consecutiveRefusals = 0;
			}
			if (keepPreviousPassOnce)
			{
				licenceReport = new DeckLicenceReport(DeckLicenceState.Ok, _savedPass);
			}
			DeckLicenceState previousState = _licenceReport.State;
			_licenceReport = licenceReport;
			DeckLicenceState reportedState = licenceReport.State;
			bool isFailureState = (uint)(reportedState - 3) <= 2u;
			_licenceFailureState = (isFailureState ? licenceReport.State : DeckLicenceState.None);
			if (licenceReport.Pass != _savedPass && !keepPreviousPassOnce)
			{
				lock (_licenceLock)
				{
					_savedPass = licenceReport.Pass;
				}
				SaveDeckSettings();
			}
			if ((licenceReport.State != previousState || licenceReport.State != DeckLicenceState.Ok) | keepPreviousPassOnce)
			{
				string logMessage;
				if (keepPreviousPassOnce)
				{
					logMessage = "kept once: access refused, checking again in a minute";
				}
				else
				{
					string stateDescription;
					switch (licenceReport.State)
					{
						case DeckLicenceState.Ok when DeckPassTokenCodec.TryParseToken(licenceReport.Pass, out DeckPassInfo pass):
							stateDescription = $"ok ({pass.Kind}, until {pass.ExpiresAt:yyyy-MM-dd})";
							break;
						case DeckLicenceState.Offline:
							stateDescription = "not confirmed: verification service unreachable";
							break;
						case DeckLicenceState.SignIn:
							stateDescription = "not confirmed: account verification unavailable";
							break;
						case DeckLicenceState.Refused:
							stateDescription = "refused: this account does not have access to Deck";
							break;
						default:
							stateDescription = licenceReport.State.ToString();
							break;
					}
					logMessage = stateDescription;
				}
				AppLogger.Log("PC Deck: pass " + logMessage);
			}
			deckLicenceState = (keepPreviousPassOnce ? DeckLicenceState.Checking : licenceReport.State);
		}
		catch (Exception exception) when (exception is OperationCanceledException || exception is CryptographicException || exception is IOException || exception is UnauthorizedAccessException || exception is InvalidOperationException || exception is DeckKeyUnavailableException)
		{
			string errorPrefix = "PC Deck: the pass could not be checked: ";
			string errorDetail;
			if (!(exception is OperationCanceledException))
			{
				errorDetail = exception.Message;
			}
			else
			{
				errorDetail = $"no answer in {LicenceCheckTimeout.TotalSeconds:0} s";
			}
			AppLogger.Log(errorPrefix + errorDetail);
			_licenceReport = ((DeckPassTokenCodec.TryParseToken(_savedPass, out DeckPassInfo fallbackPassInfo) && fallbackPassInfo.Key == text && fallbackPassInfo.ExpiresAt > DateTimeOffset.UtcNow) ? new DeckLicenceReport(DeckLicenceState.Ok, _savedPass) : new DeckLicenceReport(DeckLicenceState.Offline));
			if (_licenceReport.State == DeckLicenceState.Offline)
			{
				_licenceFailureState = DeckLicenceState.Offline;
			}
			deckLicenceState = _licenceReport.State;
		}
		finally
		{
			Interlocked.Exchange(ref _lastLicenceCheckTicks, Environment.TickCount64);
			Volatile.Write(ref _licenceCheckInProgress, 0);
		}
		ScheduleNextLicenceCheck(deckLicenceState);
	}

	private void ScheduleNextLicenceCheck(DeckLicenceState licenceState)
	{
		if (PassStore is null && licenceState != DeckLicenceState.Ok)
			return;

		if (_state == DeckState.On)
		{
			TimeSpan dueTime;
			switch (licenceState)
			{
				case DeckLicenceState.Ok:
					_licenceRetryIndex = 0;
					dueTime = LicenceRefreshInterval;
					break;
				case DeckLicenceState.SignIn:
				case DeckLicenceState.Refused:
					dueTime = SignInOrRefusalRetryInterval;
					break;
				case DeckLicenceState.Checking:
					dueTime = TimeSpan.FromMinutes(1L);
					break;
				default:
					dueTime = LicenceRetryDelays[Math.Min(_licenceRetryIndex++, LicenceRetryDelays.Length - 1)];
					break;
			}
			Timer value = new Timer((object? obj) =>
			{
				obj = CheckLicenceAsync();
			}, null, dueTime, Timeout.InfiniteTimeSpan);
			Interlocked.Exchange(ref _licenceCheckTimer, value)?.Dispose();
			if (_state != DeckState.On)
			{
				CancelScheduledLicenceCheck();
			}
		}
	}

	private static ECDsa LoadOrCreateIdentityKey()
	{
		try
		{
			if (File.Exists(GetDeckIdentityKeyPath()))
			{
				ECDsa eCDsa = ECDsa.Create();
				try
				{
					eCDsa.ImportPkcs8PrivateKey(ProtectedData.Unprotect(File.ReadAllBytes(GetDeckIdentityKeyPath()), null, DataProtectionScope.CurrentUser), out var _);
					return eCDsa;
				}
				catch
				{
					eCDsa.Dispose();
					throw;
				}
			}
		}
		catch (Exception exception) when (exception is CryptographicException || exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("PC Deck: its identity key could not be read, making a new one: " + exception.Message);
		}
		ECDsa newIdentityKey = DeckPassTokenCodec.CreateIdentityKey();
		try
		{
			Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
			File.WriteAllBytes(GetDeckIdentityKeyPath(), ProtectedData.Protect(newIdentityKey.ExportPkcs8PrivateKey(), null, DataProtectionScope.CurrentUser));
		}
		catch (Exception saveError) when (saveError is CryptographicException || saveError is IOException || saveError is UnauthorizedAccessException)
		{
			AppLogger.Log("PC Deck: its identity key could not be saved (a new pass will be needed next time): " + saveError.Message);
		}
		return newIdentityKey;
	}
}
