using System;
using System.Collections.Generic;
using System.IO;
using Glimbar.Core.Integrations;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int DemoImageSize = 240;

	private void AddDemoShelfItems(IReadOnlyList<string> paths)
	{
		// Suppress the usual automatic shelf opening while these samples arrive.
		_shelfPathsBeingAdded.UnionWith(paths);
		_shelfService.AddPaths(paths);
		RunAfterDelay(400, () => _shelfPathsBeingAdded.ExceptWith(paths));
	}

	private void SeedDemoShelf()
	{
		string folder = Path.Combine(Path.GetTempPath(), "glimbar-demo-shelf");
		Directory.CreateDirectory(folder);
		AddDemoShelfItems([
			EnsureDemoImage(folder, "Sunset over the harbour.png"),
			EnsureDemoFile(folder, "Launch film.mp4"),
			EnsureDemoFile(folder, "Night drive.mp3"),
			EnsureDemoFile(folder, "Invoice-October.pdf"),
			EnsureDemoFile(folder, "Brand kit.zip"),
			EnsureDemoFile(folder, "IslandRenderer.cs")
		]);
	}

	private void SeedDemoPhoneFile()
	{
		string path = Path.Combine(Path.GetTempPath(), "glimbar-demo.txt");
		File.WriteAllText(path, "Hello from the shelf.");
		_shelfService.AddPaths([path]);
	}

	private void SeedDemoClipboard()
	{
		_clipboardHistoryStore.SeedTexts(
			"https://example.org/notes",
			"git switch -c island-reminders",
			"#FF2D55",
			@"C:\Users\me\Documents\Quarterly report.docx",
			"The build is green: 142 tests, 38 s. Ship it after lunch, and tell the team the new island is ready to try.",
			"docs/island-notes.md");

		string image = EnsureDemoImage(Path.GetTempPath(), "glimbar-demo-clip.png");
		_clipboardHistoryStore.SeedImage(image, DemoImageSize, DemoImageSize);
		string folder = Path.Combine(Path.GetTempPath(), "Glimbar demo");
		Directory.CreateDirectory(folder);
		string invoice = EnsureDemoFile(folder, "Invoice October.pdf");
		string photos = EnsureDemoFile(folder, "Holiday photos.zip");
		_clipboardHistoryStore.SeedFiles(invoice);
		_clipboardHistoryStore.SeedFiles(image, invoice, photos);
		if (Enum.TryParse<ClipFilter>(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_CLIP_FILTER"), ignoreCase: true, out var filter))
			_clipFilter = filter;
	}

	private static string EnsureDemoFile(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		if (!File.Exists(path))
			File.WriteAllText(path, "");
		return path;
	}

	private static string EnsureDemoImage(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		if (!File.Exists(path))
			WriteTestWallpaperImage(path);
		return path;
	}

	private static void WriteTestWallpaperImage(string path)
	{
		using var surface = SKSurface.Create(new SKImageInfo(DemoImageSize, DemoImageSize));
		var canvas = surface.Canvas;
		using var paint = new SKPaint { IsAntialias = true };
		using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 160),
			new SKColor[] { new(43, 26, 94), new(255, 94, 98), new(255, 179, 71) }, SKShaderTileMode.Clamp))
		{
			paint.Shader = sky;
			canvas.DrawRect(0, 0, DemoImageSize, 160, paint);
		}
		paint.Shader = null;
		paint.Color = new SKColor(255, 224, 138);
		canvas.DrawCircle(120, 150, 34, paint);
		paint.Color = new SKColor(27, 42, 74);
		canvas.DrawRect(0, 160, DemoImageSize, 80, paint);
		paint.Color = new SKColor(255, 179, 71, 128);
		for (int reflection = 0; reflection < 6; reflection++)
			canvas.DrawRect(90 - reflection * 6, 168 + reflection * 11, 60 + reflection * 12, 3, paint);

		using var image = surface.Snapshot();
		using var data = image.Encode(SKEncodedImageFormat.Png, 90);
		File.WriteAllBytes(path, data.ToArray());
	}
}
