using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Notifications;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

public sealed record NotificationItem
{
	public uint Id { get; set; }

	public string AppName { get; set; }

	public string AppUserModelId { get; set; }

	public string Title { get; set; }

	public string Body { get; set; }

	public SKImage? Icon { get; set; }

	public NoticeGlyph Glyph { get; set; }

	public IReadOnlyList<string>? Lines { get; set; }

	public string PackageFamilyName { get; set; }

	public string Program { get; set; }

	public NotificationSourceKind Source { get; init; } = NotificationSourceKind.Internal;

	// Stable identity for notices that may be updated in place (for example one Windows toast).
	public string SourceKey { get; init; } = "";

	public NotificationItem(uint id, string appName, string appUserModelId, string title, string body, SKImage? icon, NoticeGlyph glyph = NoticeGlyph.None, IReadOnlyList<string>? lines = null, string packageFamilyName = "", string program = "")
	{
		this.Id = id;
		this.AppName = appName;
		this.AppUserModelId = appUserModelId;
		this.Title = title;
		this.Body = body;
		this.Icon = icon;
		this.Glyph = glyph;
		this.Lines = lines;
		this.PackageFamilyName = packageFamilyName;
		this.Program = program;
	}

	public IReadOnlyList<string> BodyLines => Lines ?? NoticeText.SplitBodyLines(Body);

	public NoticeLaunchTarget Launch => NoticeLaunchTarget.Resolve(AppUserModelId, PackageFamilyName, Program);

	public void Deconstruct(
		out uint id,
		out string appName,
		out string appUserModelId,
		out string title,
		out string body,
		out SKImage? icon,
		out NoticeGlyph glyph,
		out IReadOnlyList<string>? lines,
		out string packageFamilyName,
		out string program)
	{
		id = Id;
		appName = AppName;
		appUserModelId = AppUserModelId;
		title = Title;
		body = Body;
		icon = Icon;
		glyph = Glyph;
		lines = Lines;
		packageFamilyName = PackageFamilyName;
		program = Program;
	}
}
