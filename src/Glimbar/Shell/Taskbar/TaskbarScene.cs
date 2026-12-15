using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed record TaskbarScene
{
	public IReadOnlyList<TaskbarApp> Apps { get; set; }

	public IReadOnlyDictionary<string, SKImage> AppIcons { get; set; }

	public IReadOnlyList<TrayIconState> Tray { get; set; }

	public QuickStatus Quick { get; set; }

	public TaskbarExtras Extras { get; set; }

	public DateTime Now { get; set; }

	public Func<string, bool> IconLoading { get; set; }

	public Func<nint, SKImage?>? BadgeOf { get; set; }

	public IReadOnlyDictionary<string, SKImage>? LargeIcons { get; set; }

	public Func<string, AppBadge>? AppBadgeOf { get; set; }

	public Func<string, bool>? ExplorerBadgeOf { get; set; }

	public global::Glimbar.Core.Common.LanguageTag.LanguageTagValue? Input { get; set; }

	public bool Quiet { get; set; }

	public bool ShowClockSeconds { get; set; }

	public TaskbarScene(IReadOnlyList<TaskbarApp> apps, IReadOnlyDictionary<string, SKImage> appIcons, IReadOnlyList<TrayIconState> tray, QuickStatus quick, TaskbarExtras extras, DateTime now, Func<string, bool> iconLoading, Func<nint, SKImage?>? badgeOf = null, IReadOnlyDictionary<string, SKImage>? largeIcons = null, Func<string, AppBadge>? appBadgeOf = null, Func<string, bool>? explorerBadgeOf = null, global::Glimbar.Core.Common.LanguageTag.LanguageTagValue? input = null, bool quiet = false)
	{
		this.Apps = apps;
		this.AppIcons = appIcons;
		this.Tray = tray;
		this.Quick = quick;
		this.Extras = extras;
		this.Now = now;
		this.IconLoading = iconLoading;
		this.BadgeOf = badgeOf;
		this.LargeIcons = largeIcons;
		this.AppBadgeOf = appBadgeOf;
		this.ExplorerBadgeOf = explorerBadgeOf;
		this.Input = input;
		this.Quiet = quiet;
	}

	public void Deconstruct(
		out IReadOnlyList<TaskbarApp> apps,
		out IReadOnlyDictionary<string, SKImage> appIcons,
		out IReadOnlyList<TrayIconState> tray,
		out QuickStatus quick,
		out TaskbarExtras extras,
		out DateTime now,
		out Func<string, bool> iconLoading,
		out Func<nint, SKImage?>? badgeOf,
		out IReadOnlyDictionary<string, SKImage>? largeIcons,
		out Func<string, AppBadge>? appBadgeOf,
		out Func<string, bool>? explorerBadgeOf,
		out global::Glimbar.Core.Common.LanguageTag.LanguageTagValue? input,
		out bool quiet)
	{
		apps = Apps;
		appIcons = AppIcons;
		tray = Tray;
		quick = Quick;
		extras = Extras;
		now = Now;
		iconLoading = IconLoading;
		badgeOf = BadgeOf;
		largeIcons = LargeIcons;
		appBadgeOf = AppBadgeOf;
		explorerBadgeOf = ExplorerBadgeOf;
		input = Input;
		quiet = Quiet;
	}
}
