using System.IO;
using System.Text;
using System.Text.Json;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class PhoneClipPollingTests
{
	private static (string Version, string Body) Poll(PhoneShareServer.PageContent page, string? since = null)
	{
		using var response = new MemoryStream();
		page.WriteClips(response, since);
		string[] parts = Encoding.UTF8.GetString(response.ToArray()).Split("\r\n\r\n", 2);
		Assert.StartsWith("HTTP/1.1 200 OK", parts[0]);
		Assert.Contains("Cache-Control: no-store", parts[0]);
		Assert.Contains($"Content-Length: {Encoding.UTF8.GetByteCount(parts[1])}\r\n", parts[0]);
		const string header = "X-Clips-Version: ";
		var version = Assert.Single(parts[0].Split("\r\n"), line => line.StartsWith(header, StringComparison.Ordinal));
		return (version[header.Length..], parts[1]);
	}

	[Fact]
	public void FirstPageAndPollShareAVersionAndLegacyRequestsKeepTheFullArray()
	{
		string[] clips = Enumerable.Range(0, 5).Select(i => new string((char)('文' + i), 20_000)).ToArray();
		var page = new PhoneShareServer.PageContent(() => new PhonePageExtras(clips: [.. clips, "sixth"]));
		var html = page.RenderPage([], "");
		var legacy = Poll(page);
		Assert.Contains($"id=\"clips\" data-version=\"{legacy.Version}\"", html);
		Assert.Contains($"<p>{clips[0][..320]}…</p>", html);
		Assert.Contains(clips[0] + "</textarea>", html);
		Assert.DoesNotContain("sixth", html);
		Assert.Equal(clips, JsonSerializer.Deserialize<string[]>(legacy.Body));
		Assert.Equal(600_016, Encoding.UTF8.GetByteCount(legacy.Body));
		var unchanged = Poll(page, legacy.Version);
		Assert.Equal((legacy.Version, "null"), unchanged);
	}

	[Fact]
	public void InitialCopySourcePreservesALeadingBlankLineWhenTheFirstPollIsUnchanged()
	{
		string[] clips = ["\n首行为空", "\r\n第二条"];
		var page = new PhoneShareServer.PageContent(() => new PhonePageExtras(clips: clips));
		var html = page.RenderPage([], "");
		foreach (var text in clips)
			Assert.Contains($"tabindex=\"-1\">\n{text}</textarea>", html);
		Assert.Equal(clips, JsonSerializer.Deserialize<string[]>(Poll(page).Body));
	}

	[Fact]
	public void ChangesPastThePreviewAndReorderingAreVisibleButHiddenRowsDoNotInvalidateThePage()
	{
		string prefix = new('相', 320);
		string[] clips = [prefix + "旧", "第二条", "3", "4", "5", "6"];
		var page = new PhoneShareServer.PageContent(() => new PhonePageExtras(clips: clips));
		var first = Poll(page);
		clips[5] = "7";
		Assert.Equal((first.Version, "null"), Poll(page, first.Version));
		clips[0] = prefix + "新";
		var second = Poll(page, first.Version);
		Assert.NotEqual(first.Version, second.Version);
		Assert.Equal(clips.Take(5), JsonSerializer.Deserialize<string[]>(second.Body));
		(clips[0], clips[1]) = (clips[1], clips[0]);
		var moved = Poll(page, second.Version);
		Assert.NotEqual(second.Version, moved.Version);
		Assert.Equal(clips.Take(5), JsonSerializer.Deserialize<string[]>(moved.Body));
		Assert.Equal(moved, Poll(page, first.Version));
	}

	[Fact]
	public void DisablingTextSharingClearsTheListAndReenablingResendsTheText()
	{
		string[]? clips = ["<line> & </textarea>"];
		var page = new PhoneShareServer.PageContent(() => new PhonePageExtras(clips: clips));
		var enabled = Poll(page);
		Assert.Contains("&lt;line&gt; &amp; &lt;/textarea&gt;", page.RenderPage([], ""));
		clips = null;
		var disabled = Poll(page, enabled.Version);
		Assert.Equal("[]", disabled.Body);
		Assert.NotEqual(enabled.Version, disabled.Version);
		Assert.Equal("null", Poll(page, disabled.Version).Body);
		Assert.DoesNotContain("&lt;line&gt;", page.RenderPage([], ""));
		clips = ["<line> & </textarea>"];
		var resumed = Poll(page, disabled.Version);
		Assert.NotEqual(enabled.Version, resumed.Version);
		Assert.Equal(enabled.Body, resumed.Body);
	}
}
