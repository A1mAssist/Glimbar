using System;
using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

public enum TaskbarFlashApp
{
	None,
	WeChat,
	WeCom,
	Feishu,
	DingTalk
}

public static class TaskbarFlashApps
{
	public static TaskbarFlashApp Classify(string? appKeyOrPath)
	{
		if (string.IsNullOrWhiteSpace(appKeyOrPath))
			return TaskbarFlashApp.None;
		string value = appKeyOrPath.Trim();
		string file = value;
		int slash = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
		if (slash >= 0 && slash < value.Length - 1)
			file = value[(slash + 1)..];
		if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			switch (file.ToLowerInvariant())
			{
			case "wechat.exe":
			case "weixin.exe":
				return TaskbarFlashApp.WeChat;
			case "wxwork.exe":
			case "wecom.exe":
				return TaskbarFlashApp.WeCom;
			case "feishu.exe":
			case "lark.exe":
				return TaskbarFlashApp.Feishu;
			case "dingtalk.exe":
			case "dingtalklauncher.exe":
			case "dingding.exe":
				return TaskbarFlashApp.DingTalk;
			default:
				return TaskbarFlashApp.None;
			}
		}
		string lower = value.ToLowerInvariant();
		if (lower.Contains("wxwork", StringComparison.Ordinal) || lower.Contains("wecom", StringComparison.Ordinal))
			return TaskbarFlashApp.WeCom;
		if (lower.Contains("dingtalk", StringComparison.Ordinal) || lower.Contains("dingding", StringComparison.Ordinal))
			return TaskbarFlashApp.DingTalk;
		if (lower.Contains("feishu", StringComparison.Ordinal) || lower.Contains("lark", StringComparison.Ordinal))
			return TaskbarFlashApp.Feishu;
		if (lower.Contains("weixin", StringComparison.Ordinal) || lower.Contains("wechat", StringComparison.Ordinal))
			return TaskbarFlashApp.WeChat;
		return TaskbarFlashApp.None;
	}

	public static string DisplayNameKey(TaskbarFlashApp app) => app switch
	{
		TaskbarFlashApp.WeChat => "WeChat",
		TaskbarFlashApp.WeCom => "WeCom",
		TaskbarFlashApp.Feishu => "Feishu",
		TaskbarFlashApp.DingTalk => "DingTalk",
		_ => ""
	};

	public static string IdentityKey(TaskbarFlashApp app) => app switch
	{
		TaskbarFlashApp.WeChat => "wechat",
		TaskbarFlashApp.WeCom => "wecom",
		TaskbarFlashApp.Feishu => "feishu",
		TaskbarFlashApp.DingTalk => "dingtalk",
		_ => ""
	};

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
}
