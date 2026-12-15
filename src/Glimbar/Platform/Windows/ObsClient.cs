using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using ObsHello = Glimbar.Core.Clipboard.WebSocketHandshake.WebSocketHandshakeValue;

namespace Glimbar.Platform.Windows;

internal sealed class ObsClient : IDisposable
{
	private const int InitialRetryDelaySeconds = 15;

	private const int MaxRetryDelaySeconds = 60;

	private const int MaxMessageBytes = 1048576;

	private readonly object _gate = new object();

	private readonly Func<double> _getElapsedSeconds;

	private CancellationTokenSource? _cancellation;

	private ClientWebSocket? _socket;

	private int _requestCounter;

	private int _generation;

	private ObsState _state = ObsState.Empty;

	public event Action? StateChanged;

	public ObsState ObsState
	{
		get
		{
			lock (_gate)
			{
				return _state;
			}
		}
	}

	public ObsClient(Func<double> getElapsedSeconds)
	{
		_getElapsedSeconds = getElapsedSeconds;
	}

	public void ConfigureManual(bool enabled, int port, string password)
	{
		Configure(enabled, () => (Port: port, Password: password));
	}

	public void Configure(bool enabled, Func<(int Port, string Password)> credentials)
	{
		Disconnect();
		if (enabled)
		{
			CancellationTokenSource cancellation = new CancellationTokenSource();
			var token = cancellation.Token;
			_cancellation = cancellation;
			int generation = Interlocked.Increment(ref _generation);
			_ = Task.Run(() => RunConnectionLoopAsync(credentials, generation, token), token);
		}
	}

	public void Disconnect()
	{
		CancellationTokenSource? cancellationTokenSource = Interlocked.Exchange(ref _cancellation, null);
		if (cancellationTokenSource != null)
		{
			Interlocked.Increment(ref _generation);
			cancellationTokenSource.Cancel();
			cancellationTokenSource.Dispose();
			PublishState(ObsState.Empty, 0);
		}
	}

	public void ToggleRecording()
	{
		SendRequestIfConnected(WebSocketHandshake.BuildRequestMessage("ToggleRecord", NextRequestId()));
	}

	public void ToggleStreaming()
	{
		SendRequestIfConnected(WebSocketHandshake.BuildRequestMessage("ToggleStream", NextRequestId()));
	}

	private async Task RunConnectionLoopAsync(Func<(int Port, string Password)> credentials, int generation, CancellationToken cancellationToken)
	{
		int consecutiveFailures = 0;
		while (!cancellationToken.IsCancellationRequested)
		{
			try
			{
				var (port, password) = credentials();
				consecutiveFailures = await RunSessionAsync(port, password, generation, cancellationToken) ? 0 : consecutiveFailures + 1;
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception connectionError)
			{
				if (ObsState.Connected)
				{
					AppLogger.Log("OBS connection lost: " + connectionError.Message);
					consecutiveFailures = 0;
				}
				else
				{
					consecutiveFailures++;
				}
			}
			PublishState(ObsState.Empty, generation);
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(GetRetryDelaySeconds(consecutiveFailures)), cancellationToken);
			}
			catch (OperationCanceledException)
			{
				break;
			}
		}
	}

	private static int GetRetryDelaySeconds(int consecutiveFailures)
	{
		if (consecutiveFailures >= 4)
		{
			if (consecutiveFailures >= 8)
			{
				return 60;
			}
			return 30;
		}
		return 15;
	}

	private async Task<bool> RunSessionAsync(int port, string password, int generation, CancellationToken cancellationToken)
	{
		using ClientWebSocket clientWebSocket = new ClientWebSocket();
		await clientWebSocket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cancellationToken);
		lock (_gate)
		{
			if (generation != _generation)
			{
				return false;
			}
			_socket = clientWebSocket;
		}
		try
		{
			ObsHello hello = WebSocketHandshake.ParseHello((await ReceiveTextAsync(clientWebSocket, cancellationToken)) ?? "")
				?? throw new InvalidOperationException("no Hello from OBS");
			string? authentication = null;
			if (hello.Challenge is string challenge && hello.Salt is string salt)
			{
				if (password.Length == 0)
				{
					throw new InvalidOperationException("OBS asks for a password and none is set");
				}
				authentication = WebSocketHandshake.ComputeAuthenticationResponse(password, salt, challenge);
			}
			await SendTextAsync(clientWebSocket, WebSocketHandshake.BuildIdentifyMessage(authentication), cancellationToken);
			if (!WebSocketHandshake.IsIdentifiedMessage((await ReceiveTextAsync(clientWebSocket, cancellationToken)) ?? ""))
			{
				throw new InvalidOperationException("OBS rejected the password");
			}
			AppLogger.Log("OBS connected");
			ObsState obsState = ObsState.Empty;
			obsState.Connected = true;
			PublishState(obsState, generation);
			await SendTextAsync(clientWebSocket, WebSocketHandshake.BuildRequestMessage("GetRecordStatus", NextRequestId()), cancellationToken);
			await SendTextAsync(clientWebSocket, WebSocketHandshake.BuildRequestMessage("GetStreamStatus", NextRequestId()), cancellationToken);
			await SendTextAsync(clientWebSocket, WebSocketHandshake.BuildRequestMessage("GetCurrentProgramScene", NextRequestId()), cancellationToken);
			while (!cancellationToken.IsCancellationRequested)
			{
				string? message = await ReceiveTextAsync(clientWebSocket, cancellationToken);
				if (message == null)
				{
					break;
				}
				ObsState updatedState = WebSocketHandshake.ApplyObsMessage(ObsState, message, _getElapsedSeconds());
				if (updatedState != ObsState)
				{
					PublishState(updatedState, generation);
				}
			}
			return true;
		}
		finally
		{
			lock (_gate)
			{
				if (_socket == clientWebSocket)
				{
					_socket = null;
				}
			}
		}
	}

	private void SendRequestIfConnected(string requestJson)
	{
		ClientWebSocket? socket;
		lock (_gate)
		{
			socket = _socket;
		}
		if (socket != null && socket.State == WebSocketState.Open)
		{
			SendTextAsync(socket, requestJson, CancellationToken.None).ContinueWith((Task task) =>
			{
				AppLogger.Log("OBS request failed: " + task.Exception?.GetBaseException().Message);
			}, TaskContinuationOptions.OnlyOnFaulted);
		}
	}

	private static Task SendTextAsync(ClientWebSocket socket, string message, CancellationToken cancellationToken)
	{
		return socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
	}

	private static async Task<string?> ReceiveTextAsync(ClientWebSocket socket, CancellationToken cancellationToken)
	{
		byte[] array = new byte[16384];
		using MemoryStream memoryStream = new MemoryStream();
		WebSocketReceiveResult webSocketReceiveResult;
		do
		{
			webSocketReceiveResult = await socket.ReceiveAsync(array, cancellationToken);
			if (webSocketReceiveResult.MessageType == WebSocketMessageType.Close)
			{
				return null;
			}
			memoryStream.Write(array, 0, webSocketReceiveResult.Count);
			if (memoryStream.Length > 1048576)
			{
				throw new InvalidOperationException("message too large for OBS");
			}
		}
		while (!webSocketReceiveResult.EndOfMessage);
		return Encoding.UTF8.GetString(memoryStream.ToArray());
	}

	private string NextRequestId()
	{
		return Interlocked.Increment(ref _requestCounter).ToString();
	}

	private void PublishState(ObsState state, int generation)
	{
		lock (_gate)
		{
			if ((generation != 0 && generation != _generation) || _state == state)
			{
				return;
			}
			_state = state;
		}
		StateChanged?.Invoke();
	}

	public void Dispose()
	{
		Disconnect();
	}
}
