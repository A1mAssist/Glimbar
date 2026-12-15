using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

[Collection(nameof(ServiceLogCollection))]
public sealed class PhoneConnectionTests
{
	private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

	// Only a loopback listener. No adapter lookup, QR code or real phone sharing.
	private static Task Listen(PhoneShareServer server, TcpListener listener)
	{
		listener.Start();
		var type = typeof(PhoneShareServer);
		type.GetField("_listener", Instance)!.SetValue(server, listener);
		type.GetField("_shareToken", Instance)!.SetValue(server, "test");
		type.GetProperty(nameof(server.Active))!.SetValue(server, true);
		return type.GetMethod("AcceptClientsAsync", Instance)!.CreateDelegate<Func<TcpListener, Task>>(server)(listener);
	}

	[Fact]
	public async Task SplitHeadersKeepBodyPrefixAndTextContent()
	{
		using var server = new PhoneShareServer();
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		var accepting = Listen(server, listener);
		using var client = new TcpClient();
		await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint).WaitAsync(Timeout);
		string? received = null;
		server.TextReceived += text => received = text;
		using var stream = client.GetStream();
		const string body = "text=a%2Bb+line%0A";
		var head = Encoding.ASCII.GetBytes($"POST /s/test/text HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r");
		await stream.WriteAsync(head);
		await stream.WriteAsync(Encoding.ASCII.GetBytes("\n" + body));
		using var reader = new StreamReader(stream);
		Assert.StartsWith("HTTP/1.1 200", await reader.ReadToEndAsync().WaitAsync(Timeout));
		Assert.Equal("a+b line\n", received);
		server.Stop();
		await accepting.WaitAsync(Timeout);
	}

	[Fact]
	public async Task ClosingTheDrawerInterruptsPendingHeadersAndAllowsANewListener()
	{
		using var server = new PhoneShareServer();
		for (int round = 0; round < 2; round++)
		{
			using var listener = new TcpListener(IPAddress.Loopback, 0);
			var accepting = Listen(server, listener);
			using var client = new TcpClient();
			await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint).WaitAsync(Timeout);
			using var stream = client.GetStream();
			await stream.WriteAsync("GET /s/test/ HTTP/1.1\r\n"u8.ToArray());
			var clients = (HashSet<TcpClient>)typeof(PhoneShareServer).GetField("_clients", Instance)!.GetValue(server)!;
			var gate = typeof(PhoneShareServer).GetField("_gate", Instance)!.GetValue(server)!;
			Assert.True(SpinWait.SpinUntil(() => { lock (gate) return clients.Count == 1; }, Timeout));
			if (round == 0) server.Stop();
			else server.Dispose();
			await accepting.WaitAsync(Timeout);
			Assert.Empty(clients);
			try
			{
				Assert.Equal(0, await stream.ReadAsync(new byte[1]).AsTask().WaitAsync(Timeout));
			}
			catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset })
			{
				// Windows can reset a socket closed with unread data.
			}
		}
		Assert.False(server.TryStart(() => [], () => new()));
	}

	[Fact]
	public void LateUploadAndTextCannotEnterTheNextSession()
	{
		using var server = new PhoneShareServer();
		var closed = (PhoneShareServer.PageContent)typeof(PhoneShareServer).GetField("_page", Instance)!.GetValue(server)!;
		typeof(PhoneShareServer).GetProperty(nameof(server.Active))!.SetValue(server, true);
		server.Stop();
		int publications = 0;
		server.FileReceived += _ => publications++;
		server.TextReceived += _ => publications++;
		using var response = new MemoryStream();
		using var text = new MemoryStream("text=late"u8.ToArray());
		var head = HttpResponseWriter.ParseRequestHead($"POST / HTTP/1.1\r\nContent-Length: {text.Length}")!;
		server.ReceiveClipboardText(response, head, text, closed);
		var dir = Directory.CreateTempSubdirectory("Glimbar-PhoneStop-");
		try
		{
			using var body = new MemoryStream("--a\r\nfilename=test.txt\r\n\r\nlate\r\n--a--"u8.ToArray());
			var request = HttpResponseWriter.ParseRequestHead($"POST / HTTP/1.1\r\nContent-Type: multipart/form-data; boundary=a\r\nContent-Length: {body.Length}")!;
			server.ReceiveFiles(response, request, body, dir.FullName, closed);
			Assert.Empty(dir.GetFiles());
			Assert.Equal(0, response.Length);
			Assert.Equal(0, server.Uploads);
			Assert.Equal(0, publications);
		}
		finally { dir.Delete(recursive: true); }
	}
}
