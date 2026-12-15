#nullable enable
using Glimbar.Core.Clipboard;

namespace Glimbar.Tests;

public sealed class AttachmentFileNameResolverTests
{
	[Theory]
	[InlineData("test.JpG", "image/jpeg")]
	[InlineData("shot.jpeg", "image/jpeg")]
	[InlineData("photo.HEIC", "image/heic")]
	[InlineData("photo.webp", "image/webp")]
	[InlineData("photo.png", "image/png")]
	[InlineData("photo.bmp", "image/bmp")]
	[InlineData("photo.gif", "image/gif")]
	[InlineData("clip.mp4", "video/mp4")]
	[InlineData("clip.M4V", "video/mp4")]
	[InlineData("clip.mov", "video/quicktime")]
	[InlineData("clip.mkv", "video/x-matroska")]
	[InlineData("clip.webm", "video/webm")]
	[InlineData("track.mp3", "audio/mpeg")]
	[InlineData("track.m4a", "audio/mp4")]
	[InlineData("track.wav", "audio/wav")]
	[InlineData("notes.txt", "text/plain; charset=utf-8")]
	[InlineData("file.pdf", "application/pdf")]
	[InlineData("file.pdf.zip", "application/zip")]
	[InlineData("file.png.tmp", "application/octet-stream")]
	[InlineData("dir.jpg/file", "application/octet-stream")]
	[InlineData("file.jpg ", "application/octet-stream")]
	[InlineData("", "application/octet-stream")]
	public void ContentTypeUsesOnlyTheFinalExtension(string name, string expected)
	{
		Assert.Equal(expected, AttachmentFileNameResolver.ResolveContentType(fileName: name));
	}

	[Theory]
	[InlineData("", "file")]
	[InlineData(" _..._ ", "file._ ")]
	[InlineData(" _..._", "file")]
	[InlineData(".env", "file.env")]
	[InlineData(".a_", "file.a_")]
	[InlineData("中文.汉", "file")]
	[InlineData("中文.PDF", "file.PDF")]
	[InlineData("a🌍.zip", "a__.zip")]
	[InlineData("A\r\nB\"C\\D\u007f", "A__B_C_D_")]
	[InlineData(" /~;%.txt", " /~;%.txt")]
	[InlineData("report.", "report.")]
	public void AsciiFallbackRetainsPrintableCharactersAndUsableExtensions(string name, string expected)
	{
		Assert.Equal(expected, AttachmentFileNameResolver.GetAsciiFallbackName(fileName: name));
	}

	[Fact]
	public void DispositionIncludesAnAsciiNameAndTheEscapedOriginal()
	{
		const string name = "图 1+%\"\\\r\n.jpg";
		Assert.Equal("attachment; filename=\"_ 1+%____.jpg\"; filename*=UTF-8''%E5%9B%BE%201%2B%25%22%5C%0D%0A.jpg",
			AttachmentFileNameResolver.FormatContentDisposition(fileName: name));
	}
}
