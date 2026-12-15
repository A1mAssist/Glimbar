using System.IO;
using System.Text;
using System.Text.Json;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;

namespace Glimbar.Tests;

public sealed class CoreClipboardBoundaryTests
{
	[Fact]
	public void ManifestKeepsIconPriorityAndLocaleFallbacks()
	{
		const string json = """{"manifest_version":3,"name":"__MSG_title__","icons":{"64":"/big","16":"small"},"action":{"default_icon":"ideal","default_popup":"/popup"},}""";
		Assert.Equal("title", ExtensionManifestReader.ReadExtensionName(json, _ => null));
		Assert.Equal("popup", ExtensionManifestReader.ReadPopupPath(json));
		Assert.Equal("big", ExtensionManifestReader.ReadIconPath(json));
		Assert.Equal("big", ExtensionManifestReader.ReadIconPath(json, 128));
		Assert.Equal("small", ExtensionManifestReader.ReadIconPath(json, 16));
		Assert.Equal("first", ExtensionManifestReader.ReadIconPath("""{"action":{"default_icon":"/first"},"page_action":{"default_icon":"second"}}"""));
		Assert.Equal("fallback", ExtensionManifestReader.ReadOptionsPagePath("""{"options_ui":{"page":null},"options_page":"/fallback"}"""));
		Assert.Equal("en", ExtensionManifestReader.ReadDefaultLocale("{"));
		Assert.Null(ExtensionManifestReader.ReadLocalizedMessage("{", "key"));
		Assert.Equal("Name", ExtensionManifestReader.ReadLocalizedMessage("""{"Key":{"message":"Name"}}""", "key"));
	}

	[Fact]
	public void WorkerHandlesNullScriptsAndPatchesOnlyOnce()
	{
		Assert.Null(ExtensionWorkerPatcher.PatchBackgroundManifest("null", out _, out _, out _));
		var patched = ExtensionWorkerPatcher.PatchBackgroundManifest("""{"background":{"scripts":[null,"main.js"]}}""", out var source, out var wrapper, out bool module);
		Assert.NotNull(patched);
		Assert.Null(source);
		Assert.Null(wrapper);
		Assert.False(module);
		using var parsed = JsonDocument.Parse(patched);
		Assert.Equal(ExtensionWorkerPatcher.ShimFileName, parsed.RootElement.GetProperty("background").GetProperty("scripts")[0].GetString());
		Assert.Null(ExtensionWorkerPatcher.PatchBackgroundManifest(patched, out _, out _, out _));
		Assert.NotNull(ExtensionWorkerPatcher.PatchBackgroundManifest("""{"background":{"service_worker":"/js/main.js","type":"module"}}""", out source, out wrapper, out module));
		Assert.True(module);
		Assert.Equal("js/main.js", source);
		Assert.Equal("js/glimbar-background.js", wrapper);
	}

	[Fact]
	public void IrcPreservesHandshakeOrderEscapesAndMissingFields()
	{
		Assert.Equal("some_name", TwitchIrcParser.ParseChannelName("https://twitch.tv/popout/Some_Name/chat?x"));
		Assert.Equal(new[] { "CAP REQ :twitch.tv/tags twitch.tv/commands", "PASS SCHMOOPIIE", "NICK justinfan12", "JOIN #abc" }, TwitchIrcParser.BuildJoinCommands("abc", 12));
		var now = DateTimeOffset.UnixEpoch;
		var chat = TwitchIrcParser.ParseLine("@display-name=A\\sB;bits=10 :Nick!x PRIVMSG #abc :\u0001ACTION Hello\u0001", now);
		Assert.Equal(TwitchLineKind.Message, chat.Kind);
		Assert.NotNull(chat.Message);
		Assert.Equal(("A B", "nick", "Hello", "10 bits", now), (chat.Message.Author, chat.Message.Login, chat.Message.Text, chat.Message.Amount, chat.Message.At));
		Assert.Equal(TwitchLineKind.Other, TwitchIrcParser.ParseLine("@bad", now).Kind);
		Assert.Equal("Welcome · Hi", TwitchIrcParser.ParseLine("@system-msg=Welcome USERNOTICE #a :Hi", now).Message?.Text);
		Assert.Equal("user", TwitchIrcParser.ParseLine("CLEARCHAT #a :User", now).Text);
	}

	[Fact]
	public void InvalidRendererDoesNotDiscardOtherRowsOrDeleteIds()
	{
		const string json = """
            {"continuationContents":{"liveChatContinuation":{"actions":[
              {"addChatItemAction":{"item":{"liveChatTextMessageRenderer":{"id":42}}}},
              {"addChatItemAction":{"item":{"liveChatTextMessageRenderer":{"id":"ok"}}}},
              {"markChatItemAsDeletedAction":{"targetItemId":null}},
              {"markChatItemAsDeletedAction":{"targetItemId":"gone"}}
            ]}}}
            """;
		var poll = YouTubeChatParser.ParsePollResponse(json, DateTimeOffset.UnixEpoch);
		Assert.Equal("ok", Assert.Single(poll.Messages).Id);
		Assert.Equal("gone", Assert.Single(poll.Deleted));
	}

	private sealed class SplitStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(3, count));
	}

	[Fact]
	public void UploadConsumesSkippedPartsAcrossReadsAndCountsOnlySavedBytes()
	{
		const string data = "--abc\r\nfield: ignored\r\n\r\nignored\r\n--abc\r\nfilename=skip\r\n\r\nignored\r\n--abc\r\nfilename=ok\r\n\r\nhello\r\n--abc--";
		using var source = new SplitStream(Encoding.ASCII.GetBytes(data));
		using var destination = new MemoryStream();
		var saved = MultipartFormDataParser.SaveFileParts(source, "abc", name => name == "ok" ? destination : null, 5);
		Assert.Equal("ok", Assert.Single(saved));
		Assert.Equal("hello", Encoding.ASCII.GetString(destination.ToArray()));
		Assert.False(destination.CanWrite);
		source.Position = 0;
		Assert.Throws<InvalidDataException>(() => MultipartFormDataParser.SaveFileParts(source, "abc", _ => new MemoryStream(), 4));
		Assert.Null(MultipartFormDataParser.ExtractFileName("filename=CON.txt"));
	}

	[Fact]
	public void NotificationAndImageFiltersHandleAbsentInputs()
	{
		Assert.Equal("body", NotifyRequest.ParseJson("""{"title":null,"body":"body"}""")?.Title);
		Assert.Equal("Fallback", NoticeText.FromTextElements([null, "  "], " Fallback ").Title);
		Assert.False(NoticeLaunchTarget.Resolve("NotifyIconGeneratedAumid_12").CanOpen);
		Assert.False(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Path, false, null, false));
		Assert.False(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Path, false, [], false));
		Assert.True(ClipboardCaptureFilter.MatchesEntry(ClipFilter.Images, ClipType.Path, false, ["a.png", "b.JPG"], false));
	}
}
