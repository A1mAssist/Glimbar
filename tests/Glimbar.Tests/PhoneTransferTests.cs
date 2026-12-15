using System.IO;
using System.Text;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class PhoneTransferTests
{
	private static HttpHead Post(long length, string type) => HttpResponseWriter.ParseRequestHead(
		$"POST / HTTP/1.1\r\nContent-Length: {length}\r\nContent-Type: {type}")!;

	[Fact]
	public void HeadOnMissingPageSendsOnlyTheSameHeadersAsGet()
	{
		using var server = new PhoneShareServer();
		string Read(string method)
		{
			using var response = new MemoryStream();
			var request = HttpResponseWriter.ParseRequestHead($"{method} /missing HTTP/1.1")!;
			server.HandleRequest(response, request, []);
			return Encoding.UTF8.GetString(response.ToArray());
		}
		var head = Read("HEAD");
		Assert.StartsWith("HTTP/1.1 404", head);
		Assert.EndsWith("\r\n\r\n", head);
		Assert.Equal(head + "not found\n", Read("GET"));
	}

	[Fact]
	public void CompleteTextPreservesIndentationAndOnlyTheHistoryIsCapped()
	{
		using var server = new PhoneShareServer();
		string? written = null;
		using var store = new ClipboardHistoryStore { WriteText = text => written = text };
		store.SeedTexts(); // In-memory history only, no clipboard or settings access.
		server.TextReceived += text => Assert.True(store.TryCopyText(text));
		string input = "  " + new string('a', 19_997) + "🎵 + &  \r\n";
		using var body = new MemoryStream(Encoding.UTF8.GetBytes("text=" + Uri.EscapeDataString(input)));
		using var response = new MemoryStream();
		server.ReceiveClipboardText(response, Post(body.Length, "application/x-www-form-urlencoded"), body);
		Assert.Equal(input, written);
		Assert.Equal(input[..19_999], Assert.Single(store.Entries).Text);
		Assert.StartsWith("HTTP/1.1 200", Encoding.UTF8.GetString(response.ToArray()));
	}

	[Fact]
	public void InterruptedTextCannotOverwriteTheClipboardOrReportSuccess()
	{
		using var server = new PhoneShareServer();
		string? received = null;
		server.TextReceived += text => received = text;
		using var body = new MemoryStream("text=partial"u8.ToArray());
		using var response = new MemoryStream();
		server.ReceiveClipboardText(response, Post(body.Length + 1, "application/x-www-form-urlencoded"), body);
		Assert.Null(received);
		Assert.StartsWith("HTTP/1.1 400", Encoding.UTF8.GetString(response.ToArray()));
	}

	[Fact]
	public void AnOpenPageKeepsItsDownloadWhenAnotherFileWithTheSameNameIsAdded()
	{
		var root = Directory.CreateTempSubdirectory("Glimbar-PhoneDownload-");
		try
		{
			const string name = "同名 & file.txt";
			string first = Path.Combine(root.FullName, name);
			string second = Path.Combine(root.CreateSubdirectory("other").FullName, name);
			File.WriteAllText(first, "original");
			File.WriteAllText(second, "replacement");
			using var shelf = new ShelfService();
			using var server = new PhoneShareServer();
			shelf.AddPaths([first]);
			string page = PhoneFilePageRenderer.RenderPage(server.GetPhoneFiles(shelf.Items));
			string link = page.Split("<a class=\"row\" href=\"")[1].Split('"')[0];
			var request = HttpResponseWriter.ParseRequestHead($"GET /{link} HTTP/1.1")!;
			int index = Assert.IsType<int>(PhoneFilePageRenderer.ParseFileIndex(request.Path[1..]));
			string Download(HttpHead head)
			{
				using var response = new MemoryStream();
				server.SendFile(response, shelf.Items, head.Path[1..], head);
				return Encoding.UTF8.GetString(response.ToArray());
			}

			Assert.EndsWith("\r\n\r\n", Download(request with { Method = "HEAD" }));
			Assert.Equal(0, server.Downloads);
			shelf.AddPaths([second]);
			Assert.Equal(second, shelf.Items[0].Path);
			_ = server.GetPhoneFiles(shelf.Items);
			Assert.EndsWith("\r\n\r\noriginal", Download(request));
			shelf.RemoveAt(1);
			Assert.StartsWith("HTTP/1.1 404", Download(request));
			Assert.EndsWith("\r\n\r\n", Download(request with { Method = "HEAD" }));
			var stale = HttpResponseWriter.ParseRequestHead($"GET /{PhoneFilePageRenderer.BuildFileUrl(index, "old.txt")} HTTP/1.1")!;
			Assert.StartsWith("HTTP/1.1 404", Download(stale));
			Assert.Equal(1, server.Downloads);
			var legacy = HttpResponseWriter.ParseRequestHead($"GET /{PhoneFilePageRenderer.BuildFileUrl(index, name)} HTTP/1.1")!;
			Assert.EndsWith("\r\n\r\nreplacement", Download(legacy));
		}
		finally { root.Delete(recursive: true); }
	}

	[Fact]
	public void NameCollisionsAndInterruptedRetryPreserveOtherTransfers()
	{
		var root = Directory.CreateTempSubdirectory("Glimbar-PhoneTransfer-");
		var sink = AppLogger.Sink;
		try
		{
			AppLogger.Sink = _ => { };
			using var server = new PhoneShareServer();
			var received = new List<string>();
			server.FileReceived += received.Add;
			string Upload(string data, bool complete)
			{
				string form = "--sample\r\nContent-Disposition: form-data; name=\"files\"; filename=\"photo.png\"\r\n\r\n" + data;
				if (complete) form += "\r\n--sample--\r\n";
				using var body = new MemoryStream(Encoding.UTF8.GetBytes(form));
				using var response = new MemoryStream();
				server.ReceiveFiles(response, Post(body.Length, "multipart/form-data; boundary=sample"), body, root.FullName);
				return Encoding.UTF8.GetString(response.ToArray());
			}

			string existing = Path.Combine(root.FullName, "photo.png");
			File.WriteAllText(existing, "original");
			root.CreateSubdirectory("photo (2).png");
			Assert.StartsWith("HTTP/1.1 200", Upload("complete", true));
			Assert.StartsWith("HTTP/1.1 400", Upload("incomplete", false));
			Assert.Equal(1, server.Uploads);
			Assert.Equal("original", File.ReadAllText(existing));
			Assert.Equal("complete", File.ReadAllText(Assert.Single(received)));
			Assert.Equal("photo (3).png", Path.GetFileName(received[0]));
			Assert.Equal(2, root.GetFiles().Length);
		}
		finally
		{
			AppLogger.Sink = sink;
			root.Delete(recursive: true);
		}
	}
}
