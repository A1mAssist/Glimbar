using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Rendering;
using QRCoder;
using Glimbar.Core.Clipboard;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Windows;

internal sealed class PhoneShareServer : IDisposable
{
	private sealed class PrefixedBodyStream(byte[] prefix, Stream body) : Stream
	{
		private int _position;

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (_position >= prefix.Length)
				return body.Read(buffer, offset, count);

			int copied = Math.Min(count, prefix.Length - _position);
			Array.Copy(prefix, _position, buffer, offset, copied);
			_position += copied;
			return copied;
		}

		public override bool CanRead => true;

		public override bool CanSeek => false;

		public override bool CanWrite => false;

		public override long Length => throw new NotSupportedException();

		public override long Position
		{
			get => throw new NotSupportedException();
			set => throw new NotSupportedException();
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			throw new NotSupportedException();
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}
	}

	private const long MaxUploadBytes = 4294967296L;

	private const long MaxSessionBytes = 17179869184L;

	private const int MaxTextBytes = 65536;
	private const int MultipartOverheadBytes = 65536;

	private const int MaxRequests = 6;

	private static readonly TimeSpan TransferTimeout = TimeSpan.FromMinutes(10L);

	private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(15L);

	private readonly object _gate = new object();

	private readonly HashSet<TcpClient> _clients = [];
	private bool _disposed;

	private TcpListener? _listener;

	private string _shareToken = "";

	private long _uploadedBytes;

	private Func<IReadOnlyList<ShelfItem>> _getShelfItems = () => Array.Empty<ShelfItem>();
	// Shelf snapshots retain each item's identity as new files are inserted at the front.
	private readonly ConditionalWeakTable<ShelfItem, string> _downloadIds = new();

	private PageContent _page = new(() => PhonePageExtras.Empty);

	public bool Active { get; private set; }

	public bool IsPublicNetwork { get; private set; }

	public string Url { get; private set; } = "";

	public bool[][] QrModules { get; private set; } = Array.Empty<bool[]>();

	public int Downloads { get; private set; }

	public int Uploads { get; private set; }

	public event Action<string>? FileReceived;

	public event Action<string>? TextReceived;

	public event Action? StatusChanged;

	public static string GetDownloadDirectory()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Glimbar");
	}

	public bool TryStart(Func<IReadOnlyList<ShelfItem>> getShelfItems, Func<PhonePageExtras> getPageExtras)
	{
		lock (_gate)
		{
			if (_disposed) return false;
			if (Active)
			{
				return true;
			}
			IPAddress? localAddress = GetLocalNetworkAddress();
			if (localAddress == null)
			{
				PlatformLog.Log("Phone share: no Wi-Fi or Ethernet address to serve on");
				return false;
			}
			try
			{
				TcpListener listener = new TcpListener(IPAddress.Any, 0);
				listener.Start(8);
				_listener = listener;
				_getShelfItems = getShelfItems;
				_page = new PageContent(getPageExtras);
				_shareToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
				int port = ((IPEndPoint)listener.LocalEndpoint).Port;
				Url = $"http://{localAddress}:{port}/s/{_shareToken}/";
				QrModules = CreateQrModules(Url);
				Uploads = 0;
				Downloads = 0;
				_uploadedBytes = 0L;
				Active = true;
				IsPublicNetwork = false;
				Task.Run(() => AcceptClientsAsync(listener));
				PlatformLog.Log($"Phone share listening on {localAddress}:{port}");
				Task.Run(() =>
				{
					if (IsPublicNetworkAddress(localAddress))
					{
						lock (_gate)
						{
							if (!Active || _listener != listener)
							{
								return;
							}
							IsPublicNetwork = true;
						}
						PlatformLog.Log("Phone share: the network is Public, and Windows turns phones away there");
						StatusChanged?.Invoke();
					}
				});
				return true;
			}
			catch (SocketException exception)
			{
				PlatformLog.Log("Phone share could not listen: " + exception.Message);
				return false;
			}
		}
	}

	public void Stop()
	{
		TcpClient[] closing;
		lock (_gate)
		{
			if (!Active) return;
			Active = false;
			Url = "";
			QrModules = Array.Empty<bool[]>();
			_shareToken = "";
			_getShelfItems = static () => Array.Empty<ShelfItem>();
			_page = new PageContent(() => PhonePageExtras.Empty);
			try
			{
				_listener?.Stop();
			}
			catch (SocketException error)
			{
				if (error.SocketErrorCode is not (SocketError.NotSocket or SocketError.OperationAborted))
					PlatformLog.Log($"Phone share listener stop failed: {error.SocketErrorCode}");
			}
			_listener = null;
			closing = [.. _clients];
			_clients.Clear();
		}
		// Unblock outstanding reads and writes without holding the session lock.
		foreach (var client in closing) client.Dispose();
	}

	private async Task AcceptClientsAsync(TcpListener listener)
	{
		while (true)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync();
			}
			catch (Exception error) when (error is SocketException or InvalidOperationException)
			{
				lock (_gate)
				{
					if (Active && _listener == listener)
						PlatformLog.Log("Phone share stopped accepting requests: " + error.Message);
				}
				return;
			}
			lock (_gate)
			{
				if (_listener != listener || _clients.Count >= MaxRequests)
				{
					client.Dispose();
					if (_listener != listener) return;
					continue;
				}
				_clients.Add(client);
			}
			_ = Task.Run(() => ProcessClientAsync(client, listener));
		}
	}

	private async Task ProcessClientAsync(TcpClient client, TcpListener listener)
	{
		try
		{
			client.SendTimeout = (int)TransferTimeout.TotalMilliseconds;
			using NetworkStream networkStream = client.GetStream();
			var (httpHead, bodyPrefix) = await ReadRequestHeadAsync(networkStream);
			PageContent page;
			lock (_gate)
			{
				if (_listener != listener) return;
				page = _page;
			}
			if (httpHead is null)
			{
				WriteError(networkStream, 400, "bad request");
				return;
			}
			networkStream.ReadTimeout = (int)TransferTimeout.TotalMilliseconds;
			HandleRequest(networkStream, httpHead, bodyPrefix, page);
		}
		catch (Exception error)
		{
			lock (_gate)
			{
				if (_listener != listener) return;
			}
			PlatformLog.Log("Phone share request failed: " + error.Message);
		}
		finally
		{
			client.Dispose();
			lock (_gate) _clients.Remove(client);
		}
	}

	internal void HandleRequest(Stream networkStream, HttpHead httpHead, byte[] bodyPrefix, PageContent? page = null)
	{
		page ??= _page;
		bool headersOnly = httpHead.Method == "HEAD";
		if (page != _page || !TryResolveShareRoute(httpHead.Path, out string route))
		{
			WriteError(networkStream, 404, "not found", headersOnly);
			return;
		}
		string method = httpHead.Method;
		if (method is "GET" or "HEAD" && route.StartsWith("f/", StringComparison.Ordinal))
		{
			SendFile(networkStream, _getShelfItems(), route, httpHead, page);
			return;
		}
		if (method == "POST")
		{
			PrefixedBodyStream body = new PrefixedBodyStream(bodyPrefix, networkStream);
			if (route == "upload")
			{
				ReceiveFiles(networkStream, httpHead, body, GetDownloadDirectory(), page);
				return;
			}
			if (route == "text")
			{
				ReceiveClipboardText(networkStream, httpHead, body, page);
				return;
			}
		}
		else if (method == "GET")
		{
			if (route == "")
			{
				WriteHtml(networkStream, page.RenderPage(GetPhoneFiles(_getShelfItems()), ""));
				return;
			}
			if (route == "clips")
			{
				page.WriteClips(networkStream, httpHead.Query.GetValueOrDefault("since"));
				return;
			}
		}
		WriteError(networkStream, 404, "not found", headersOnly);
	}

	private bool TryResolveShareRoute(string requestPath, out string route)
	{
		route = "";
		string shareToken = _shareToken;
		if (shareToken.Length == 0 || !requestPath.StartsWith("/s/", StringComparison.Ordinal))
		{
			return false;
		}
		int separatorIndex = requestPath.IndexOf('/', 3);
		if (separatorIndex < 0)
		{
			return false;
		}
		byte[] suppliedBytes = Encoding.ASCII.GetBytes(requestPath[3..separatorIndex]);
		byte[] expectedBytes = Encoding.ASCII.GetBytes(shareToken);
		if (suppliedBytes.Length != expectedBytes.Length || !CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes))
		{
			return false;
		}
		route = requestPath[(separatorIndex + 1)..];
		return true;
	}

	internal sealed class PageContent(Func<PhonePageExtras> getExtras)
	{
		private readonly object _gate = new();
		private string[] _clips = [];
		private long _version;
		private string _versionText = "0";
		private byte[]? _unchangedResponse;
		private byte[]? _fullResponse;

		private PhonePageExtras RefreshClips()
		{
			PhonePageExtras extras;
			try
			{
				extras = getExtras();
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Phone page extras: " + exception.Message);
				extras = PhonePageExtras.Empty;
			}
			// The caller may edit a list in place. Compare the visible texts, including
			// their full contents and order, before reusing either response.
			var clips = extras.Clips ?? Array.Empty<string>();
			int count = Math.Min(clips.Count, PhoneFilePageRenderer.MaximumClipCount);
			if (count == _clips.Length)
			{
				int i = 0;
				while (i < count && _clips[i] == clips[i]) i++;
				if (i == count) return extras;
			}
			_clips = clips.Take(count).ToArray();
			_versionText = (++_version).ToString(CultureInfo.InvariantCulture);
			_unchangedResponse = _fullResponse = null;
			return extras;
		}

		internal string RenderPage(IReadOnlyList<PhoneFile> files, string statusMessage)
		{
			PhonePageExtras extras;
			string version;
			lock (_gate)
			{
				extras = RefreshClips() with { Clips = _clips };
				version = _versionText;
			}
			return PhoneFilePageRenderer.RenderPage(files, statusMessage, extras, version);
		}

		internal void WriteClips(Stream responseStream, string? since)
		{
			byte[] response;
			lock (_gate)
			{
				RefreshClips();
				// Older pages omit 'since' and always receive the original JSON array.
				response = since == _versionText
					? _unchangedResponse ??= EncodeClips("null")
					: _fullResponse ??= EncodeClips(PhoneFilePageRenderer.SerializeClips(_clips));
			}
			responseStream.Write(response);
		}

		private byte[] EncodeClips(string body) => HttpResponseWriter.EncodeResponse(200, "application/json; charset=utf-8",
			Encoding.UTF8.GetBytes(body), $"X-Clips-Version: {_versionText}\r\n");
	}

	internal IReadOnlyList<PhoneFile> GetPhoneFiles(IReadOnlyList<ShelfItem> shelfItems)
	{
		return shelfItems.Select(item => new PhoneFile(item.Name, item.IsDirectory ? 0 : GetFileLength(item.Path), item.IsDirectory)
		{
			DownloadId = item.IsDirectory ? null : _downloadIds.GetValue(item, static _ => Guid.NewGuid().ToString("N"))
		}).ToArray();
	}

	private static long GetFileLength(string path)
	{
		try
		{
			return new FileInfo(path).Length;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			return 0L;
		}
	}

	private ShelfItem? FindDownload(IReadOnlyList<ShelfItem> shelfItems, string route, HttpHead request)
	{
		if (PhoneFilePageRenderer.ParseFileIndex(route) is not int index) return null;
		if (request.Query.TryGetValue("item", out var id))
			return shelfItems.FirstOrDefault(item => _downloadIds.TryGetValue(item, out var currentId) && id == currentId);

		// Older links carry only a slot and an optional, already decoded name.
		var item = shelfItems.ElementAtOrDefault(index);
		int separator = route.IndexOf('/', 2);
		if (separator >= 0 && separator + 1 < route.Length && item?.Name != route[(separator + 1)..]) return null;
		return item;
	}

	internal void SendFile(Stream responseStream, IReadOnlyList<ShelfItem> shelfItems, string route, HttpHead request, PageContent? page = null)
	{
		page ??= _page;
		bool headersOnly = request.Method == "HEAD";
		var shelfItem = FindDownload(shelfItems, route, request);
		if (shelfItem == null || shelfItem.IsDirectory)
		{
			WriteError(responseStream, 404, "File no longer on the shelf. Refresh the page on your phone.", headersOnly);
			return;
		}
		FileStream fileStream;
		try
		{
			fileStream = new FileStream(shelfItem.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			WriteError(responseStream, 404, "file is gone", headersOnly);
			return;
		}
		using (fileStream)
		{
			byte[] responseHeaders = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {AttachmentFileNameResolver.ResolveContentType(shelfItem.Name)}\r\nContent-Length: {fileStream.Length}\r\nContent-Disposition: {AttachmentFileNameResolver.FormatContentDisposition(shelfItem.Name)}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
			responseStream.Write(responseHeaders);
			if (headersOnly) return;
			fileStream.CopyTo(responseStream);
		}
		lock (_gate)
		{
			if (_page != page) return;
			Downloads++;
		}
		StatusChanged?.Invoke();
	}

	internal void ReceiveFiles(Stream responseStream, HttpHead request, Stream body, string directory, PageContent? page = null)
	{
		page ??= _page;
		string? boundary = request.ReadMultipartBoundary();
		if (boundary == null)
		{
			WriteError(responseStream, 400, "expected a multipart form");
			return;
		}
		long uploadLimit = Math.Min(MaxUploadBytes, MaxSessionBytes - Interlocked.Read(in _uploadedBytes));
		if (uploadLimit <= 0 || request.ContentLength > uploadLimit + MultipartOverheadBytes)
		{
			WriteError(responseStream, 413, "too much for one session");
			return;
		}
		Directory.CreateDirectory(directory);
		List<string> uploadedFiles = new List<string>();
		try
		{
			MultipartFormDataParser.SaveFileParts(body, boundary, (string path) =>
			{
				FileStream file = CreateUploadFile(directory, path);
				// A failed request may only roll back files it actually created.
				uploadedFiles.Add(file.Name);
				return file;
			}, uploadLimit);
		}
		catch (InvalidDataException exception)
		{
			RemovePartialUploads(uploadedFiles);
			WriteError(responseStream, exception.Message.Contains("large") ? 413 : 400, exception.Message);
			return;
		}
		catch (Exception transferError) when (transferError is IOException || transferError is SocketException || transferError is ObjectDisposedException || transferError is UnauthorizedAccessException)
		{
			RemovePartialUploads(uploadedFiles);
			PlatformLog.Log("Phone upload cut off: " + transferError.Message);
			return;
		}
		bool stopped;
		lock (_gate)
		{
			stopped = _page != page;
			if (!stopped)
			{
				Interlocked.Add(ref _uploadedBytes, Math.Max(0L, request.ContentLength));
				Uploads += uploadedFiles.Count;
			}
		}
		if (stopped)
		{
			RemovePartialUploads(uploadedFiles);
			return;
		}
		foreach (string uploadedPath in uploadedFiles)
		{
			FileReceived?.Invoke(uploadedPath);
		}
		StatusChanged?.Invoke();
		string statusMessage;
		if (uploadedFiles.Count != 1)
		{
			statusMessage = $"Sent {uploadedFiles.Count} files to the PC";
		}
		else
		{
			statusMessage = "Sent 1 file to the PC";
		}
		WriteHtml(responseStream, page.RenderPage(GetPhoneFiles(_getShelfItems()), statusMessage));
	}

	private static void RemovePartialUploads(IEnumerable<string> uploadedFiles)
	{
		foreach (string item in uploadedFiles)
		{
			try
			{
				File.Delete(item);
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
			{
				PlatformLog.Log("Phone upload: partial file not deleted: " + exception.Message);
			}
		}
	}

	internal void ReceiveClipboardText(Stream responseStream, HttpHead request, Stream body, PageContent? page = null)
	{
		page ??= _page;
		if (request.ContentLength <= 0 || request.ContentLength > MaxTextBytes)
		{
			WriteError(responseStream, 413, "text too long");
			return;
		}
		byte[] bodyBytes = new byte[request.ContentLength];
		if (body.ReadAtLeast(bodyBytes, bodyBytes.Length, throwOnEndOfStream: false) != bodyBytes.Length)
		{
			WriteError(responseStream, 400, "incomplete text");
			return;
		}
		string? clipboardText = HttpResponseWriter.ParseQueryString(Encoding.UTF8.GetString(bodyBytes)).GetValueOrDefault("text");
		lock (_gate)
		{
			if (_page != page) return;
		}
		if (string.IsNullOrWhiteSpace(clipboardText))
		{
			WriteHtml(responseStream, page.RenderPage(GetPhoneFiles(_getShelfItems()), ""));
			return;
		}
		TextReceived?.Invoke(clipboardText);
		WriteHtml(responseStream, page.RenderPage(GetPhoneFiles(_getShelfItems()), "Text sent to the PC"));
	}

	private static FileStream CreateUploadFile(string directory, string name)
	{
		string stem = Path.GetFileNameWithoutExtension(name);
		string extension = Path.GetExtension(name);
		for (int suffix = 1; ; suffix++)
		{
			string candidate = Path.Combine(directory, suffix == 1 ? name : $"{stem} ({suffix}){extension}");
			try
			{
				return new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException && Path.Exists(candidate))
			{
				// Another upload may have claimed this name, even within the same form.
			}
		}
	}

	private static async Task<(HttpHead? Head, byte[] Prefix)> ReadRequestHeadAsync(NetworkStream stream)
	{
		const int limit = 16384;
		using var timeout = new CancellationTokenSource();
		byte[] buffer = ArrayPool<byte>.Shared.Rent(limit);
		int length = 0;
		try
		{
			while (length < limit)
			{
				timeout.CancelAfter(HeaderTimeout);
				int read = await stream.ReadAsync(buffer.AsMemory(length, limit - length), timeout.Token);
				if (read == 0) break;
				int start = Math.Max(0, length - HttpResponseWriter.HeaderTerminator.Length + 1);
				length += read;
				int offset = buffer.AsSpan(start, length - start).IndexOf(HttpResponseWriter.HeaderTerminator);
				if (offset < 0) continue;
				int end = start + offset;
				var head = HttpResponseWriter.ParseRequestHead(Encoding.UTF8.GetString(buffer, 0, end));
				return (head, buffer[(end + HttpResponseWriter.HeaderTerminator.Length)..length]);
			}
			return (null, []);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
		}
	}

	private static void WriteError(Stream responseStream, int statusCode, string message, bool headersOnly = false)
	{
		byte[] body = Encoding.UTF8.GetBytes(message + "\n");
		byte[] response = HttpResponseWriter.EncodeResponse(statusCode, "text/plain; charset=utf-8", body);
		responseStream.Write(response, 0, headersOnly ? response.Length - body.Length : response.Length);
	}

	private static void WriteHtml(Stream responseStream, string html)
	{
		responseStream.Write(HttpResponseWriter.EncodeResponse(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html), ""));
	}

	internal static IPAddress? GetLocalNetworkAddress()
	{
		return GetDefaultRouteAddress() ?? FindActiveAdapterAddress();
	}

	private static IPAddress? GetDefaultRouteAddress()
	{
		try
		{
			using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
			socket.Connect(new IPEndPoint(IPAddress.Parse("192.0.2.1"), 9));
			if (socket.LocalEndPoint is IPEndPoint endpoint && IsLocalAddress(endpoint.Address) && IsPhysicalAdapter(endpoint.Address))
				return endpoint.Address;
			return null;
		}
		catch (SocketException)
		{
			return null;
		}
	}

	private static IPAddress? FindActiveAdapterAddress()
	{
		try
		{
			foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces().OrderBy(adapter => IsVirtualAdapter(adapter) ? 1 : 0))
			{
				if (adapter.OperationalStatus != OperationalStatus.Up)
				{
					continue;
				}
				if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
				{
					continue;
				}
				IPInterfaceProperties properties = adapter.GetIPProperties();
				if (properties.GatewayAddresses.Any((GatewayIPAddressInformation gateway) => gateway.Address.AddressFamily == AddressFamily.InterNetwork))
				{
					UnicastIPAddressInformation? unicastIPAddressInformation = properties.UnicastAddresses.FirstOrDefault((UnicastIPAddressInformation unicastAddress) => unicastAddress.Address.AddressFamily == AddressFamily.InterNetwork);
					if (unicastIPAddressInformation != null)
					{
						return unicastIPAddressInformation.Address;
					}
				}
			}
		}
		catch (NetworkInformationException networkError)
		{
			PlatformLog.Log("Network interfaces unavailable: " + networkError.Message);
		}
		return null;
	}

	private static bool IsLocalAddress(IPAddress address)
	{
		byte[] addressBytes = address.GetAddressBytes();
		if (addressBytes[0] != 10 && (addressBytes[0] != 172 || addressBytes[1] < 16 || addressBytes[1] > 31) && (addressBytes[0] != 192 || addressBytes[1] != 168))
		{
			if (addressBytes[0] == 169)
			{
				return addressBytes[1] == 254;
			}
			return false;
		}
		return true;
	}

	private static bool IsVirtualAdapter(NetworkInterface adapter)
	{
		string text = (adapter.Description + " " + adapter.Name).ToLowerInvariant();
		if (!text.Contains("virtual") && !text.Contains("hyper-v") && !text.Contains("vmware") && !text.Contains("vpn") && !text.Contains("tap-") && !text.Contains("wireguard") && !text.Contains("tailscale") && !text.Contains("zerotier"))
		{
			return text.Contains("vethernet");
		}
		return true;
	}

	private static NetworkInterface? FindAdapter(IPAddress address)
	{
		try
		{
			return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault((NetworkInterface networkInterface) => networkInterface.GetIPProperties().UnicastAddresses.Any((UnicastIPAddressInformation unicastIPAddressInformation) => unicastIPAddressInformation.Address.Equals(address)));
		}
		catch (NetworkInformationException)
		{
			return null;
		}
	}

	private static bool IsPhysicalAdapter(IPAddress address)
	{
		NetworkInterface? networkInterface = FindAdapter(address);
		if (networkInterface != null)
		{
			return !IsVirtualAdapter(networkInterface);
		}
		return false;
	}

	internal static bool IsPublicNetworkAddress(IPAddress address)
	{
		try
		{
			int? interfaceIndex = FindAdapter(address)?.GetIPProperties().GetIPv4Properties()?.Index;
			if (!interfaceIndex.HasValue)
			{
				return false;
			}
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\StandardCimv2", "SELECT InterfaceIndex, NetworkCategory FROM MSFT_NetConnectionProfile");
			using var profiles = managementObjectSearcher.Get();
			foreach (ManagementObject profile in profiles)
			{
				using (profile)
				{
					if (Convert.ToInt32(profile["InterfaceIndex"]) == interfaceIndex && Convert.ToInt32(profile["NetworkCategory"]) == 0)
					{
						return true;
					}
				}
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Network category unknown: " + exception.Message);
		}
		return false;
	}

	public static PhoneShareState CreateDemoState()
	{
		return new PhoneShareState(true, "http://192.168.1.20:52310/s/4f9c1e7ab2d08e35/", CreateQrModules("http://192.168.1.20:52310/s/4f9c1e7ab2d08e35/"), 0, 0, "");
	}

	internal static bool[][] CreateQrModules(string payload)
	{
		using QRCodeGenerator generator = new QRCodeGenerator();
		using QRCodeData qrCode = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.L);
		int count = qrCode.ModuleMatrix.Count;
		bool[][] modules = new bool[count][];
		for (int row = 0; row < count; row++)
		{
			modules[row] = new bool[count];
			for (int column = 0; column < count; column++)
			{
				modules[row][column] = qrCode.ModuleMatrix[row][column];
			}
		}
		return modules;
	}

	public void Dispose()
	{
		lock (_gate) _disposed = true;
		Stop();
	}
}
