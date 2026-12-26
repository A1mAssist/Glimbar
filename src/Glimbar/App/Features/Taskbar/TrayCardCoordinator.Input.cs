using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	internal void BuildInput(TaskbarOverlayCoordinator overlays)
	{
		// A click in the picker can activate the card. Keep the original typing target.
		nint target = TaskbarActivator.GetForeignForegroundWindow();
		if (target == 0) target = overlays.ActiveOverlay?.LastPolledForegroundWindow ?? 0;
		long active = target != 0 ? KeyboardLayoutService.GetWindowLayout(target) : 0;
		var layouts = KeyboardLayoutService.GetLoadedLayouts();
		string Name(long id)
		{
			string description = KeyboardLayoutService.GetLayoutDescription(id);
			if (KeyboardLayoutService.IsMicrosoftPinyinDescription(description) ||
				id == active && KeyboardLayoutService.GetCachedInputMode(id).IsMicrosoftPinyin)
				return GlimbarLocalization.Translate("Microsoft Pinyin");
			return description.Length > 0 ? description : KeyboardLayoutTracker.LanguageName(id);
		}
		void Change(Func<bool> request)
		{
			if (TaskbarActivator.IsForeignProcessWindow(target))
			{
				overlays.EnsureShellHost(target);
				if (request()) return;
			}
			NotificationCoordinator.OpenPath("ms-settings:regionlanguage");
		}
		InputControls(layouts.Select(id => (id, Name(id))), active,
			id => Change(() => KeyboardLayoutService.TryRequestLayoutChange(target, id)),
			() => Change(() => KeyboardLayoutService.TryToggleChineseInputMode(target)));
	}

	internal void InputControls(IEnumerable<(long Id, string Name)> layouts, long active, Action<long> change, Action toggle)
	{
		Heading(GlimbarIcon.Keyboard, GlimbarLocalization.Translate("Input language"));
		Body.Children.Add(Scroll);
		foreach (var (id, name) in layouts)
		{
			var icon = LanguageTag.IsSimplifiedChineseLayout(id) ? GlimbarIcon.InputMethod : GlimbarIcon.Keyboard;
			Choice(icon, name, id == active, () => { Dismiss(); if (id != active) change(id); });
		}
		if (List.Children.Count == 0) List.Children.Add(Label(L("没有可用的键盘", "No keyboards available")));
		Body.Children.Add(Separator());
		if (LanguageTag.IsSimplifiedChineseLayout(active))
			Footer(GlimbarIcon.EnglishInput, L("切换中英文模式", "Switch Chinese / English mode"), () => { Dismiss(); toggle(); });
		Footer(GlimbarIcon.Settings, GlimbarLocalization.Translate("Language preferences"), () => Settings("ms-settings:regionlanguage"));
	}
}
