using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Core.UiSupport;

public static class PhoneFilePageRenderer
{
	private static class PhoneFilePageRendererState
	{
		public static readonly string _fileIcon = WrapSvg("<path d=\"M13 10H18L12 16L6 10H11V3H13V10ZM4 19H20V12H22V20C22 20.5523 21.5523 21 21 21H3C2.44772 21 2 20.5523 2 20V12H4V19Z\"/>");

		public static readonly string _uploadIcon = WrapSvg("<path d=\"M4 19H20V12H22V20C22 20.5523 21.5523 21 21 21H3C2.44772 21 2 20.5523 2 20V12H4V19ZM13 9V16H11V9H6L12 3L18 9H13Z\"/>");

		public static readonly string _headerIcon = WrapSvg("<path d=\"M9.9997 15.1709L19.1921 5.97852L20.6063 7.39273L9.9997 17.9993L3.63574 11.6354L5.04996 10.2212L9.9997 15.1709Z\"/>");

		private static string WrapSvg(string svgBody)
		{
			return "<svg viewBox=\"0 0 24 24\" fill=\"currentColor\" aria-hidden=\"true\">" + svgBody + "</svg>";
		}
	}

	public const int MaximumClipCount = 5;

	private const int _clipPreviewLength = 320;

	private const string _defaultAccentColor = "#0A84FF";

	private static readonly Lazy<string> _pageShellHtml = new Lazy<string>(() => ReadEmbeddedResource("Sora", "sora-latin.woff2") + ReadEmbeddedResource("IBM Plex Mono", "ibm-plex-mono-latin.woff2"));

	public static string RenderPage(IReadOnlyList<PhoneFile> files, string title = "", PhonePageExtras? extras = null) =>
		RenderPage(files, title, extras, null);

	public static string RenderPage(IReadOnlyList<PhoneFile> files, string title, PhonePageExtras? extras, string? clipsVersion)
	{
		extras ??= PhonePageExtras.Empty;
		string accentColor = (IsHexColor(extras.AccentHex) ? extras.AccentHex : "#0A84FF");
		StringBuilder builder = new StringBuilder(98304);
		builder.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">").Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1,viewport-fit=cover\">").Append("<meta name=\"theme-color\" content=\"#0c0c0e\"><title>Glimbar</title><style>")
			.Append(_pageShellHtml.Value)
			.Append(":root{--accent:")
			.Append(accentColor)
			.Append(";--on-accent:")
			.Append(ResolveAccentColor(accentColor))
			.Append('}')
			.Append(PhonePageResources.Styles)
			.Append("</style></head><body><main>");
		AppendHeader(builder, extras.PcName, title);
		int sectionNumber = 1;
		AppendDownloadSection(builder, files, sectionNumber++);
		AppendUploadSection(builder, sectionNumber++);
		IReadOnlyList<string> clips = extras.Clips ?? Array.Empty<string>();
		AppendCopiedTextSection(builder, clips, (clips.Count > 0) ? sectionNumber++ : sectionNumber, clipsVersion);
		AppendFooter(builder, sectionNumber);
		builder.Append("<footer>Straight from your phone to your PC over this Wi-Fi. Nothing goes through the internet. This page stops working when the code closes on the PC.</footer>");
		builder.Append("</main><script>").Append(PhonePageResources.Script).Append("</script></body></html>");
		return builder.ToString();
	}

	private static void AppendHeader(StringBuilder builder, string title, string subtitle)
	{
		string encodedPcName = ((title.Length > 0) ? EncodeHtml(title) : "your PC");
		builder.Append("<div class=\"island\"><span class=\"dot\" aria-hidden=\"true\"></span><b>").Append(encodedPcName).Append("</b></div>");
		builder.Append("<p class=\"kicker\">Glimbar &middot; same Wi-Fi</p>");
		builder.Append("<h1>Swap files with <span>").Append(encodedPcName).Append("</span>.</h1>");
		if (subtitle.Length > 0)
		{
			builder.Append("<p class=\"note\" role=\"status\">").Append(PhoneFilePageRendererState._headerIcon).Append(EncodeHtml(subtitle))
				.Append("</p>");
		}
	}

	private static void AppendSectionHeader(StringBuilder builder, int number, string title, string hint = "")
	{
		builder.Append("<div class=\"label\"><span>").Append(number.ToString("00")).Append("</span><b>")
			.Append(title)
			.Append("</b>");
		if (hint.Length > 0)
		{
			builder.Append("<span class=\"end\">").Append(hint).Append("</span>");
		}
		builder.Append("</div>");
	}

	private static void AppendDownloadSection(StringBuilder builder, IReadOnlyList<PhoneFile> clips, int sectionNumber)
	{
		int fileCount = Enumerable.Count(clips, (PhoneFile entry) => !entry.IsDirectory);
		builder.Append("<section>");
		AppendSectionHeader(builder, sectionNumber, "From the PC", "<a href=\"./\">Refresh</a>");
		if (clips.Count == 0)
		{
			builder.Append("<p class=\"empty\">Nothing on the shelf right now. Drop files on the island, then refresh.</p>");
		}
		else if (fileCount > 1)
		{
			builder.Append("<p class=\"hint\">").Append(fileCount).Append(" files on the shelf. Tap one to save it.</p>");
		}
		for (int fileIndex = 0; fileIndex < clips.Count; fileIndex++)
		{
			PhoneFile file = clips[fileIndex];
			if (file.IsDirectory)
			{
				builder.Append("<div class=\"row dim\"><span class=\"name\">").Append(EncodeHtml(file.Name)).Append("</span><span class=\"meta\">folder, open it on the PC</span></div>");
				continue;
			}
			string extension = Path.GetExtension(file.Name).TrimStart('.');
			string link = BuildFileUrl(fileIndex, file.Name);
			if (file.DownloadId != null)
				link += "?item=" + Uri.EscapeDataString(file.DownloadId);
			builder.Append("<a class=\"row\" href=\"").Append(EncodeHtml(link)).Append("\" download=\"")
				.Append(EncodeHtml(file.Name))
				.Append("\"><span class=\"name\">")
				.Append(EncodeHtml(file.Name))
				.Append("</span><span class=\"meta\">");
			int extensionLength = extension.Length;
			if (extensionLength > 0 && extensionLength <= 5)
			{
				builder.Append(EncodeHtml(extension)).Append(" &middot; ");
			}
			builder.Append(FormatFileSize(file.Bytes)).Append("</span><span class=\"go\">").Append(PhoneFilePageRendererState._fileIcon)
				.Append("</span></a>");
		}
		builder.Append("</section>");
	}

	private static void AppendUploadSection(StringBuilder builder, int sectionNumber)
	{
		builder.Append("<section>");
		AppendSectionHeader(builder, sectionNumber, "To the PC", "");
		builder.Append("<form id=\"up\" method=\"post\" action=\"upload\" enctype=\"multipart/form-data\">").Append("<label class=\"btn paper\"><input type=\"file\" name=\"files\" multiple>").Append(PhoneFilePageRendererState._uploadIcon)
			.Append("Choose photos or files</label>")
			.Append("<p class=\"hint\" id=\"picked\">They land in Downloads\\Glimbar and on the island's shelf.</p>")
			.Append("<div class=\"bar\" hidden><i></i></div>")
			.Append("<button type=\"submit\" class=\"btn accent\">Send to the PC</button></form></section>");
	}

	public static string SerializeClips(IReadOnlyList<string>? clips)
	{
		if (clips != null && clips.Count != 0)
		{
			return JsonSerializer.Serialize(clips.Take(MaximumClipCount).ToArray());
		}
		return "[]";
	}

	private static void AppendCopiedTextSection(StringBuilder builder, IReadOnlyList<string> clips, int sectionNumber, string? version)
	{
		builder.Append("<section id=\"clips\"");
		if (version != null)
			builder.Append(" data-version=\"").Append(EncodeHtml(version)).Append('"');
		builder.Append(clips.Count > 0 ? ">" : " hidden>");
		AppendSectionHeader(builder, sectionNumber, "Copied on the PC", "");
		int visibleCount = Math.Min(clips.Count, MaximumClipCount);
		for (int index = 0; index < visibleCount; index++)
		{
			string text = clips[index];
			string preview = text.Length > _clipPreviewLength ? text[.._clipPreviewLength] + "…" : text;
			builder.Append("<div class=\"clip\"><p>").Append(EncodeHtml(preview)).Append("</p>")
				.Append("<button type=\"button\" class=\"copy\">Copy</button>")
				.Append("<textarea class=\"src\" aria-hidden=\"true\" tabindex=\"-1\">");
			// HTML consumes the first newline immediately after a textarea start tag.
			if (text.StartsWith('\n') || text.StartsWith('\r'))
				builder.Append('\n');
			builder.Append(EncodeHtml(text)).Append("</textarea></div>");
		}
		builder.Append("</section>");
	}

	private static void AppendFooter(StringBuilder builder, int sectionNumber)
	{
		builder.Append("<section>");
		AppendSectionHeader(builder, sectionNumber, "Text to the PC", "");
		builder.Append("<form method=\"post\" action=\"text\"><textarea name=\"text\" placeholder=\"Paste a link or a note. It lands on the PC's clipboard.\" rows=\"3\"></textarea>").Append("<button type=\"submit\" class=\"btn accent\">Send text</button></form></section>");
	}

	private static string ResolveAccentColor(string hexColor)
	{
		return AccentPalette.FromColors(new RgbColor(Convert.ToByte(hexColor.Substring(1, 2), 16), Convert.ToByte(hexColor.Substring(3, 2), 16), Convert.ToByte(hexColor.Substring(5, 2), 16)), AccentPalette.Black).Text.ToString();
	}

	private static bool IsHexColor(string value)
	{
		if (value.Length == 7 && value[0] == '#')
		{
			return value.Skip(1).All(Uri.IsHexDigit);
		}
		return false;
	}

	public static string BuildFileUrl(int index, string fileName)
	{
		return "f/" + index.ToString(CultureInfo.InvariantCulture) + "/" + Uri.EscapeDataString(fileName);
	}

	public static int? ParseFileIndex(string path)
	{
		if (!path.StartsWith("f/", StringComparison.Ordinal))
		{
			return null;
		}
		string relativePath = path.Substring(2);
		int separator = relativePath.IndexOf('/');
		string indexText = ((separator < 0) ? relativePath : relativePath.Substring(0, separator));
		int digitCount = indexText.Length;
		if (digitCount <= 0 || digitCount > 6 || !indexText.All(char.IsAsciiDigit))
		{
			return null;
		}
		return int.Parse(indexText, CultureInfo.InvariantCulture);
	}

	public static string EncodeHtml(string text)
	{
		return WebUtility.HtmlEncode(text);
	}

	public static string FormatFileSize(long bytes)
	{
		if (bytes < 1048576)
		{
			if (bytes < 1024)
			{
				return $"{bytes} B";
			}
			return $"{(double)bytes / 1024.0:0} KB";
		}
		if (bytes < 1073741824)
		{
			return $"{(double)bytes / 1048576.0:0.#} MB";
		}
		return $"{(double)bytes / 1073741824.0:0.##} GB";
	}

	private static string ReadEmbeddedResource(string wrapper, string resourceName)
	{
		using Stream? stream = typeof(PhoneFilePageRenderer).Assembly.GetManifestResourceStream("Glimbar.Core.Fonts." + resourceName);
		if (stream == null)
		{
			return "";
		}
		using MemoryStream memoryStream = new MemoryStream();
		stream.CopyTo(memoryStream);
		return "@font-face{font-family:\"" + wrapper + "\";src:url(data:font/woff2;base64," + Convert.ToBase64String(memoryStream.ToArray()) + ") format(\"woff2\");font-weight:100 900;font-display:swap}";
	}
}
