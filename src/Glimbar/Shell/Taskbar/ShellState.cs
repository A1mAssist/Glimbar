using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed record ShellState
{
	public IReadOnlyList<TaskWindow> Windows { get; set; }

	public IReadOnlyList<TrayIconState> Tray { get; set; }

	public IReadOnlyDictionary<string, SKImage> AppIcons { get; set; }

	public IReadOnlyDictionary<string, RunningApp> Running { get; set; }

	public IReadOnlySet<string> IconsLoading { get; set; }

	public bool AllIconsLoading { get; set; }

	public IReadOnlyDictionary<nint, SKImage>? Badges { get; set; }

	public IReadOnlyDictionary<string, SKImage>? LargeIcons { get; set; }

	public IReadOnlyDictionary<string, AppBadge>? AppBadges { get; set; }

	public IReadOnlySet<string>? ExplorerBadged { get; set; }

	public static readonly IReadOnlySet<string> EmptyIconKeys = new HashSet<string>();

	public static readonly ShellState Empty = new ShellState(Array.Empty<TaskWindow>(), Array.Empty<TrayIconState>(), new Dictionary<string, SKImage>(), new Dictionary<string, RunningApp>(), EmptyIconKeys, true);

	public ShellState(IReadOnlyList<TaskWindow> windows, IReadOnlyList<TrayIconState> tray, IReadOnlyDictionary<string, SKImage> appIcons, IReadOnlyDictionary<string, RunningApp> running, IReadOnlySet<string> iconsLoading, bool allIconsLoading = false, IReadOnlyDictionary<nint, SKImage>? badges = null, IReadOnlyDictionary<string, SKImage>? largeIcons = null, IReadOnlyDictionary<string, AppBadge>? appBadges = null, IReadOnlySet<string>? explorerBadged = null)
	{
		this.Windows = windows;
		this.Tray = tray;
		this.AppIcons = appIcons;
		this.Running = running;
		this.IconsLoading = iconsLoading;
		this.AllIconsLoading = allIconsLoading;
		this.Badges = badges;
		this.LargeIcons = largeIcons;
		this.AppBadges = appBadges;
		this.ExplorerBadged = explorerBadged;
	}

	public bool IsIconLoading(string iconKey)
	{
		if (!AllIconsLoading)
		{
			return IconsLoading.Contains(iconKey);
		}
		return true;
	}

	public SKImage? GetWindowBadge(nint windowHandle)
	{
		if (Badges == null || !Badges.TryGetValue(windowHandle, out SKImage? value))
		{
			return null;
		}
		return value;
	}

	public AppBadge GetAppBadge(string appKey)
	{
		if (AppBadges == null || !AppBadges.TryGetValue(appKey, out var value))
		{
			return AppBadge.Empty;
		}
		return value;
	}

	public bool HasExplorerBadge(string appKey)
	{
		if (ExplorerBadged != null)
		{
			return ExplorerBadged.Contains(appKey);
		}
		return false;
	}

	public void Deconstruct(
		out IReadOnlyList<TaskWindow> windows,
		out IReadOnlyList<TrayIconState> tray,
		out IReadOnlyDictionary<string, SKImage> appIcons,
		out IReadOnlyDictionary<string, RunningApp> running,
		out IReadOnlySet<string> iconsLoading,
		out bool allIconsLoading,
		out IReadOnlyDictionary<nint, SKImage>? badges,
		out IReadOnlyDictionary<string, SKImage>? largeIcons,
		out IReadOnlyDictionary<string, AppBadge>? appBadges,
		out IReadOnlySet<string>? explorerBadged)
	{
		windows = Windows;
		tray = Tray;
		appIcons = AppIcons;
		running = Running;
		iconsLoading = IconsLoading;
		allIconsLoading = AllIconsLoading;
		badges = Badges;
		largeIcons = LargeIcons;
		appBadges = AppBadges;
		explorerBadged = ExplorerBadged;
	}
}
