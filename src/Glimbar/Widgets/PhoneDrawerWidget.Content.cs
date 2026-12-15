using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class PhoneDrawerWidget
{
	private DrawerLayouts GetLayouts(float scale)
	{
		if (_titleLayout is not { UsesCurrentFont: true } || _bodyLayout is null || _captionLayout is null || Math.Abs(_layoutScale - scale) >= 0.001f)
		{
			_titleLayout?.Dispose();
			_bodyLayout?.Dispose();
			_captionLayout?.Dispose();
			_titleLayout = new TextLayoutEngine(14.5f * scale);
			_bodyLayout = new TextLayoutEngine(13f * scale);
			_captionLayout = new TextLayoutEngine(12f * scale);
			_layoutScale = scale;
		}
		return new DrawerLayouts(_titleLayout, _bodyLayout, _captionLayout);
	}

	private static PhoneDrawerRow CreateWrappedRow(TextLayoutEngine layout, string text, SKColor color, bool bold, float maxWidth, float gapAfter, PhoneDrawerPart part = PhoneDrawerPart.None)
	{
		var (runs, lines) = layout.LayoutWords(from word in text.Split(' ')
											   select (w: word, bold: bold, color: color), 0f, maxWidth);
		return new PhoneDrawerRow(layout, runs, lines, false, gapAfter, part);
	}

	private static PhoneDrawerRow CreateInlineRow(TextLayoutEngine layout, string text, SKColor color, float maxWidth, float indent, float gapAfter)
	{
		List<PlacedRun> runs = new List<PlacedRun>();
		float x = indent;
		foreach (ShapedTextRun run in layout.ShapeEllipsizedText(text, false, maxWidth - indent))
		{
			runs.Add(new PlacedRun(run, x, 0, color));
			x += run.Width;
		}
		return new PhoneDrawerRow(layout, runs, 1, true, gapAfter, PhoneDrawerPart.None);
	}

	private List<PhoneDrawerRow> BuildRows(PhoneViewSnapshot snapshot, float width, float scale, DrawerLayouts layouts)
	{
		var (title, body, caption) = layouts;
		SKColor secondaryColor = GetForegroundColor().WithAlpha(184);
		SKColor captionColor = GetForegroundColor().WithAlpha(140);
		List<ShelfItem> files = snapshot.Shelf.Where(item => !item.IsDirectory).ToList();
		List<PhoneDrawerRow> rows = new List<PhoneDrawerRow> { CreateWrappedRow(title, GlimbarLocalization.Translate("Scan the code with your phone's camera."), GetForegroundColor(), true, width, 10f * scale) };
		if (!snapshot.State.Receiving)
		{
			if (files.Count == 0)
			{
				rows.Add(CreateWrappedRow(body, GlimbarLocalization.Translate("The shelf is empty. Drop files on the island and your phone can download them from here."), secondaryColor, false, width, 6f * scale));
				rows.Add(CreateWrappedRow(caption, GlimbarLocalization.Translate("Your phone can still send photos, files and text to this PC."), captionColor, false, width, 0f));
			}
			else
			{
				rows.Add(CreateWrappedRow(body, (files.Count == 1) ? GlimbarLocalization.Translate("Your phone gets the file on the shelf:") : GlimbarLocalization.TranslateFormat("Your phone gets the {0} files on the shelf:", files.Count), secondaryColor, false, width, 6f * scale));
				int visibleCount = files.Count > _maxShelfItems ? _maxShelfItems - 1 : files.Count;
				for (int fileIndex = 0; fileIndex < visibleCount; fileIndex++)
				{
					rows.Add(CreateInlineRow(body, files[fileIndex].Name, GetForegroundColor(), width, 16f * scale, 3f * scale));
				}
				if (files.Count > visibleCount)
				{
					rows.Add(CreateInlineRow(body, GlimbarLocalization.TranslateFormat("and {0} more", files.Count - visibleCount), secondaryColor, width, 16f * scale, 3f * scale));
				}
				rows.Add(CreateWrappedRow(caption, GlimbarLocalization.Translate("Drop more on the island to add them. Your phone can send photos and text back too."), captionColor, false, width, 0f));
			}
		}
		else
		{
			rows.Add(CreateWrappedRow(body, GlimbarLocalization.Translate("Send photos, files or text from your phone. Files land on the shelf, text on the clipboard."), secondaryColor, false, width, 6f * scale));
			if (files.Count > 0)
			{
				rows.Add(CreateWrappedRow(caption, (files.Count == 1) ? GlimbarLocalization.Translate("Your phone can also download the file on the shelf.") : GlimbarLocalization.TranslateFormat("Your phone can also download the {0} files on the shelf.", files.Count), captionColor, false, width, 0f));
			}
		}
		rows[^1] = rows[^1] with { GapAfter = 12f * scale };
		rows.Add(CreateWrappedRow(caption, snapshot.State.ClipboardOnPhone ? GlimbarLocalization.Translate("Your copied text is on the phone page too. Turn off") : GlimbarLocalization.Translate("Show your copied text on the phone too"), _accentColor, false, width, 0f, PhoneDrawerPart.Clipboard));
		if (snapshot.State.Status == "public")
		{
			rows[^1] = rows[^1] with { GapAfter = 12f * scale };
			rows.Add(CreateWrappedRow(body, GlimbarLocalization.Translate("Windows blocks phones on a Public network."), _warningColor, true, width, 2f * scale));
			rows.Add(CreateWrappedRow(caption, GlimbarLocalization.Translate("Set this network to Private in Wi-Fi settings."), _accentColor, false, width, 0f, PhoneDrawerPart.Network));
		}
		int downloads = snapshot.State.Downloads;
		int uploads = snapshot.State.Uploads;
		if (downloads + uploads > 0)
		{
			rows[^1] = rows[^1] with { GapAfter = 12f * scale };
			string transferSummary = string.Join(", ", new string[2]
			{
				(downloads > 0) ? GlimbarLocalization.TranslateFormat("{0} sent", downloads) : "",
				(uploads > 0) ? GlimbarLocalization.TranslateFormat("{0} received", uploads) : ""
			}.Where((string label) => label.Length > 0));
			rows.Add(CreateWrappedRow(caption, transferSummary, _accentColor, true, width, 0f));
		}
		return rows;
	}
}
