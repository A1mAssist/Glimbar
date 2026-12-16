using System.Reflection;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class IslandRendererFileTypesTests
{
	private static readonly Func<ShelfItem, GlimbarIcon> GetIcon = Bind<GlimbarIcon>("GetFileTypeIcon");
	private static readonly Func<ShelfItem, (SKColor From, SKColor To)> GetGradient =
		Bind<(SKColor, SKColor)>("GetFileTypeGradient");

	private static Func<ShelfItem, T> Bind<T>(string name) =>
		typeof(IslandRenderer).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!
			.CreateDelegate<Func<ShelfItem, T>>();

	public static TheoryData<string, string, uint, uint> KnownExtensions()
	{
		var cases = new TheoryData<string, string, uint, uint>();

		// ARGB values captured from the original icon and gradient methods.
		Add("bmp gif heic jfif jpe jpeg jpg png psd svg tif tiff webp", GlimbarIcon.Image, 0xFFFF9F0A, 0xFFFF2D55);
		Add("avi m4v mkv mov mp4 webm", GlimbarIcon.Video, 0xFF5E5CE6, 0xFF0A84FF);
		Add("aac flac m4a mp3 ogg wav", GlimbarIcon.Music, 0xFFFF375F, 0xFFBF5AF2);
		Add("pdf", GlimbarIcon.File, 0xFFE53935, 0xFFC2185B);
		Add("7z gz rar tar zip", GlimbarIcon.File, 0xFFC98B2E, 0xFF8D5A1E);
		Add("doc docx md rtf txt", GlimbarIcon.File, 0xFF2B7CE9, 0xFF1A4FA0);
		Add("csv xls xlsx", GlimbarIcon.File, 0xFF21A366, 0xFF106B41);
		Add("key ppt pptx", GlimbarIcon.File, 0xFFF06A2A, 0xFFC23B16);
		Add("cs css html js json ps1 py ts xml", GlimbarIcon.File, 0xFF30B06A, 0xFF1D7A48);
		return cases;

		void Add(string extensions, GlimbarIcon icon, uint from, uint to)
		{
			foreach (string extension in extensions.Split(' '))
			{
				cases.Add(extension, icon.ToString(), from, to);
				cases.Add(extension.ToUpperInvariant(), icon.ToString(), from, to);
			}
		}
	}

	[Theory]
	[MemberData(nameof(KnownExtensions))]
	public void ExtensionSelectsIconAndOrderedGradient(string extension, string icon, uint from, uint to)
	{
		var item = new ShelfItem("sample", "sample", extension, false);
		Assert.Equal(icon, GetIcon(item).ToString());
		Assert.Equal((new SKColor(from), new SKColor(to)), GetGradient(item));
	}

	[Theory]
	[InlineData("")]
	[InlineData("bin")]
	[InlineData(".jpg")]
	[InlineData("png ")]
	[InlineData("tar.gz")]
	public void UnrecognizedExtensionUsesGenericFileStyle(string extension)
	{
		var item = new ShelfItem("sample.jpg", "sample.jpg", extension, false);
		Assert.Equal(GlimbarIcon.File, GetIcon(item));
		Assert.Equal((new SKColor(0xFF7A8292), new SKColor(0xFF4A505C)), GetGradient(item));
	}

	[Fact]
	public void DirectoryTakesPrecedenceOverExtension()
	{
		var folder = new ShelfItem("photos.jpg", "photos.jpg", "jpg", true);
		Assert.Equal(GlimbarIcon.Folder, GetIcon(folder));
		Assert.Equal((new SKColor(0xFFFFC43D), new SKColor(0xFFFF8A00)), GetGradient(folder));
	}
}
