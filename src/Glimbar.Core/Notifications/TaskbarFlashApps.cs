using System;
using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

public enum TaskbarFlashApp
{
	None,
	WeChat,
	WeCom,
	Feishu,
	DingTalk,
	WhatsApp,
	Telegram,
	Discord,
	Slack,
	Signal,
	Messenger,
	Teams,
	Line,
	Viber,
	Zalo,
	KakaoTalk,
	Element,
	QQ
}

public static class TaskbarFlashApps
{
	private sealed record Definition(
		TaskbarFlashApp App,
		string DisplayNameKey,
		string IdentityKey,
		string[] ExecutableNames,
		string[] IdentityFragments,
		string[] ExactIdentifiers);

	private static readonly Definition[] Definitions =
	[
		new(TaskbarFlashApp.WeChat, "WeChat", "wechat", ["Weixin", "WeChat"], ["weixin", "wechat"], ["微信"]),
		// QQ Music, QQ Browser and QQ Chat Exporter are different applications.
		new(TaskbarFlashApp.QQ, "QQ", "qq", ["QQ", "QQNT"], [], ["qq", "qqnt", "腾讯qq", "tencent.qq", "tencent.qqnt", "com.tencent.qq", "com.tencent.qqnt"]),
		new(TaskbarFlashApp.WeCom, "WeCom", "wecom", ["WXWork", "WeCom"], ["wxwork", "wecom"], ["企业微信"]),
		new(TaskbarFlashApp.Feishu, "Feishu", "feishu", ["Feishu", "Lark"], ["feishu", "lark"], ["飞书"]),
		new(TaskbarFlashApp.DingTalk, "DingTalk", "dingtalk", ["DingTalk", "DingTalkLauncher", "Dingding"], ["dingtalk", "dingding"], ["钉钉"]),
		new(TaskbarFlashApp.WhatsApp, "WhatsApp", "whatsapp", ["WhatsApp.Root", "WhatsApp"], ["whatsapp"], []),
		new(TaskbarFlashApp.Telegram, "Telegram", "telegram", ["Telegram"], ["telegram"], []),
		new(TaskbarFlashApp.Discord, "Discord", "discord", ["Discord", "DiscordPTB", "DiscordCanary"], ["discord"], []),
		new(TaskbarFlashApp.Slack, "Slack", "slack", ["Slack"], ["slack"], []),
		new(TaskbarFlashApp.Signal, "Signal", "signal", ["Signal"], ["signal"], []),
		new(TaskbarFlashApp.Messenger, "Messenger", "messenger", ["Messenger"], ["messenger"], []),
		new(TaskbarFlashApp.Teams, "Microsoft Teams", "teams", ["ms-teams", "Teams"], ["msteams", "ms-teams", "microsoft teams"], ["teams"]),
		new(TaskbarFlashApp.Line, "LINE", "line", ["LINE"], ["linecorp", "line-desktop", "line_desktop", "naver.line"], ["line"]),
		new(TaskbarFlashApp.Viber, "Viber", "viber", ["Viber"], ["viber"], []),
		new(TaskbarFlashApp.Zalo, "Zalo", "zalo", ["Zalo"], ["zalo"], []),
		new(TaskbarFlashApp.KakaoTalk, "KakaoTalk", "kakaotalk", ["KakaoTalk"], ["kakaotalk"], []),
		new(TaskbarFlashApp.Element, "Element", "element", ["Element"], ["element.io", "im.riot", "element-desktop", "element_desktop"], ["element"])
	];

	private static readonly Dictionary<string, TaskbarFlashApp> ExecutableIndex = BuildExecutableIndex();

	public static TaskbarFlashApp Classify(string? appKeyOrPath)
	{
		if (string.IsNullOrWhiteSpace(appKeyOrPath))
			return TaskbarFlashApp.None;
		string value = appKeyOrPath.Trim();
		const string appsFolder = @"shell:AppsFolder\";
		if (value.StartsWith(appsFolder, StringComparison.OrdinalIgnoreCase)) value = value[appsFolder.Length..];
		string file = value;
		int slash = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
		if (slash >= 0 && slash < value.Length - 1)
			file = value[(slash + 1)..];
		if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
			return ExecutableIndex.TryGetValue(file, out TaskbarFlashApp executableApp) ? executableApp : TaskbarFlashApp.None;

		string lower = value.ToLowerInvariant();
		foreach (Definition definition in Definitions)
		{
			foreach (string exact in definition.ExactIdentifiers)
			{
				if (lower == exact)
					return definition.App;
			}
		}
		foreach (Definition definition in Definitions)
		{
			foreach (string fragment in definition.IdentityFragments)
			{
				if (lower.Contains(fragment, StringComparison.Ordinal))
					return definition.App;
			}
		}
		return TaskbarFlashApp.None;
	}

	public static TaskbarFlashApp ClassifyToast(string? appUserModelId, string? appName, string? program = null)
	{
		TaskbarFlashApp app = Classify(appUserModelId);
		if (app == TaskbarFlashApp.None) app = Classify(program);
		return app != TaskbarFlashApp.None ? app : Classify(appName);
	}

	public static string DisplayNameKey(TaskbarFlashApp app) => Find(app)?.DisplayNameKey ?? "";

	public static string IdentityKey(TaskbarFlashApp app) => Find(app)?.IdentityKey ?? "";

	/// <summary>Executable names (without extension) used for icon lookup and owner verification.</summary>
	public static IReadOnlyList<string> ProcessNames(TaskbarFlashApp app) => Find(app)?.ExecutableNames ?? [];

	/// <summary>Reuses the Windows notification block list: any entry that names the app (exe, path or AUMID) blocks its flash alert.</summary>
	public static bool IsBlocked(TaskbarFlashApp app, IReadOnlyCollection<string>? blockedApps)
	{
		if (app == TaskbarFlashApp.None || blockedApps is null || blockedApps.Count == 0)
			return false;
		foreach (string entry in blockedApps)
			if (!string.IsNullOrWhiteSpace(entry) && Classify(entry) == app)
				return true;
		return false;
	}

	private static Definition? Find(TaskbarFlashApp app)
	{
		if (app == TaskbarFlashApp.None)
			return null;
		foreach (Definition definition in Definitions)
			if (definition.App == app)
				return definition;
		return null;
	}

	private static Dictionary<string, TaskbarFlashApp> BuildExecutableIndex()
	{
		var index = new Dictionary<string, TaskbarFlashApp>(StringComparer.OrdinalIgnoreCase);
		foreach (Definition definition in Definitions)
			foreach (string executableName in definition.ExecutableNames)
				index[executableName + ".exe"] = definition.App;
		return index;
	}
}
