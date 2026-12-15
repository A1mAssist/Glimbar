using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckHttpServer(DeckHttpHandler handler, X509Certificate2 certificate, Action<string>? log = null, int maxConnections = 32) : IDisposable
{
	private static readonly TimeSpan _handshakeTimeout = TimeSpan.FromSeconds(10L);

	private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(30L);

	private static readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(1L);

	private const int _readBufferSize = 16384;

	private const int _maxDrainBytes = 1048576;

	private readonly object _gate = new();
	private bool _disposed;

	private readonly SemaphoreSlim _connectionSlots = new SemaphoreSlim(maxConnections, maxConnections);

	private TcpListener? _listener;

	private CancellationTokenSource? _cancellation;

	public int Port { get; private set; }

	public void Start(IPAddress address, int port)
	{
		lock (_gate)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			if (_listener == null)
			{
				TcpListener tcpListener = new TcpListener(address, port)
				{
					ExclusiveAddressUse = true
				};
				tcpListener.Start(16);
				Port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
				_listener = tcpListener;
				_cancellation = new CancellationTokenSource();
				var token = _cancellation.Token;
				_ = Task.Run(() => AcceptLoop(tcpListener, token));
			}
		}
	}

	public void Stop()
	{
		lock (_gate)
		{
			if (_listener == null)
			{
				return;
			}
			_listener.Stop();
			_listener = null;
			_cancellation?.Cancel();
			_cancellation?.Dispose();
			_cancellation = null;
		}
		handler.ReleasePressedButtons();
	}

	private async Task AcceptLoop(TcpListener listener, CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			TcpClient tcpClient;
			try
			{
				tcpClient = await listener.AcceptTcpClientAsync(cancellationToken);
			}
			catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
			{
				break;
			}
			bool acquired;
			lock (_gate)
			{
				acquired = !_disposed && !cancellationToken.IsCancellationRequested && _connectionSlots.Wait(0);
			}
			if (!acquired)
			{
				log?.Invoke("PC Deck: too many connections, dropping one");
				tcpClient.Dispose();
				continue;
			}
			_ = Task.Run(async () =>
			{
				try
				{
					await HandleClient(tcpClient, cancellationToken);
				}
				catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException or AuthenticationException)
				{
					if (!cancellationToken.IsCancellationRequested && error is AuthenticationException)
						log?.Invoke("PC Deck: TLS handshake failed.");
				}
				catch (Exception ex3)
				{
					log?.Invoke("PC Deck connection failed: " + ex3.Message);
				}
				finally
				{
					tcpClient.Dispose();
					lock (_gate)
					{
						if (!_disposed) _connectionSlots.Release();
					}
				}
			}, CancellationToken.None);
		}
	}

	private async Task HandleClient(TcpClient client, CancellationToken cancellationToken)
	{
		client.NoDelay = true;
		string address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
		await using SslStream sslStream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
		using (CancellationTokenSource cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
		{
			cancellationTokenSource.CancelAfter(_handshakeTimeout);
			await sslStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
			{
				ServerCertificate = certificate
			}, cancellationTokenSource.Token);
		}
		await ProcessRequestsAsync(sslStream, address, handler.RouteRequest, cancellationToken);
	}

	private static Task ProcessRequestsAsync(Stream stream, string address, Func<DeckRequest, DeckResponse> routeRequest,
		CancellationToken cancellationToken) =>
		ProcessRequestsWithTimeoutAsync(stream, address, routeRequest, cancellationToken, _requestTimeout);

	private static async Task ProcessRequestsWithTimeoutAsync(Stream stream, string address, Func<DeckRequest, DeckResponse> routeRequest,
		CancellationToken cancellationToken, TimeSpan timeout)
	{
		byte[] buffer = new byte[_readBufferSize];
		int buffered = 0;
		while (!cancellationToken.IsCancellationRequested)
		{
			using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			requestTimeout.CancelAfter(timeout);
			var requestToken = requestTimeout.Token;
			int headerEnd;
			while ((headerEnd = buffer.AsSpan(0, buffered).IndexOf(HttpResponseWriter.HeaderTerminator)) < 0)
			{
				if (buffered == buffer.Length)
				{
					await WriteResponse(stream, CreateErrorResponse(400), false, requestToken);
					return;
				}
				int read = await stream.ReadAsync(buffer.AsMemory(buffered), requestToken);
				if (read == 0)
					return;
				buffered += read;
			}

			HttpHead? head = HttpResponseWriter.ParseRequestHead(Encoding.UTF8.GetString(buffer, 0, headerEnd));
			if (head is null || head.ContentLength < 0)
			{
				await WriteResponse(stream, CreateErrorResponse(400), false, requestToken);
				return;
			}
			if (head.ContentLength > DeckHttpHandler.MaxRequestBodyBytes)
			{
				await WriteResponse(stream, CreateErrorResponse(413), false, requestToken);
				await DrainStream(stream, requestToken);
				return;
			}

			int bodyStart = headerEnd + HttpResponseWriter.HeaderTerminator.Length;
			byte[] body = new byte[head.ContentLength];
			int bufferedBodyBytes = Math.Min(buffered - bodyStart, body.Length);
			int bodyBytes = bufferedBodyBytes;
			buffer.AsSpan(bodyStart, bodyBytes).CopyTo(body);
			while (bodyBytes < body.Length)
			{
				int read = await stream.ReadAsync(body.AsMemory(bodyBytes), requestToken);
				if (read == 0)
					return;
				bodyBytes += read;
			}

			// Keep any bytes already read for the next request on this connection.
			// Bytes read directly into body never occupied the header buffer.
			int consumed = bodyStart + bufferedBodyBytes;
			buffered -= consumed;
			if (buffered > 0) buffer.AsSpan(consumed, buffered).CopyTo(buffer);

			var request = new DeckRequest(head.Method, head.Path, GetHeader(head, "host"), head.ContentType,
				GetHeader(head, "authorization"), body, address, GetHeader(head, "user-agent"));
			requestToken.ThrowIfCancellationRequested();
			var response = routeRequest(request);
			bool keepAlive = !GetHeader(head, "connection").Equals("close", StringComparison.OrdinalIgnoreCase);
			await WriteResponse(stream, response, keepAlive, requestToken);
			if (!keepAlive)
				return;
		}
	}

	private static async Task DrainStream(Stream stream, CancellationToken cancellationToken)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(_drainTimeout);
		byte[] buffer = new byte[_readBufferSize];
		int remaining = _maxDrainBytes;
		try
		{
			while (remaining > 0)
			{
				int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(remaining, buffer.Length)), timeout.Token);
				if (read == 0) return;
				remaining -= read;
			}
		}
		catch (Exception error) when (error is OperationCanceledException or IOException)
		{
			// The size error was already sent. Only propagate shutdown requested by the caller.
			cancellationToken.ThrowIfCancellationRequested();
		}
	}

	private static string GetHeader(HttpHead head, string name)
	{
		return head.Headers.GetValueOrDefault(name, "");
	}

	private static DeckResponse CreateErrorResponse(int statusCode)
	{
		return new DeckResponse(statusCode, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(HttpResponseWriter.GetStatusReasonPhrase(statusCode) + "\n"), "no-store");
	}

	private static async Task WriteResponse(Stream stream, DeckResponse response, bool keepAlive, CancellationToken cancellationToken)
	{
		string headers = $"HTTP/1.1 {response.Status} {HttpResponseWriter.GetStatusReasonPhrase(response.Status)}\r\n" +
			$"Content-Type: {response.ContentType}\r\nContent-Length: {response.Body.Length}\r\nCache-Control: {response.Cache}\r\n" +
			DeckHttpHandler.SecurityHeaders + $"Connection: {(keepAlive ? "keep-alive" : "close")}\r\n\r\n";
		await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), cancellationToken);
		if (response.Body.Length != 0)
		{
			await stream.WriteAsync(response.Body, cancellationToken);
		}
		await stream.FlushAsync(cancellationToken);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
		}
		Stop();
		_connectionSlots.Dispose();
	}
}
