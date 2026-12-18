using System;
using System.Text.Json;

namespace Glimbar.Core.Agents.Activity;

internal static class AgentMessageFields
{
	public static JsonElement GetField(JsonElement element, string name) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) ? field : default;

	public static string GetString(JsonElement element, string name)
	{
		var field = GetField(element, name);
		return field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : "";
	}

	public static bool IsTrue(JsonElement element, string name) =>
		GetField(element, name).ValueKind == JsonValueKind.True;

	public static JsonElement GetObject(JsonElement element, string name)
	{
		var field = GetField(element, name);
		return field.ValueKind == JsonValueKind.Object ? field : default;
	}

	public static bool TryGetArray(JsonElement element, string name, out JsonElement array)
	{
		array = GetField(element, name);
		return array.ValueKind == JsonValueKind.Array;
	}

	public static string GetToolFileName(JsonElement input)
	{
		string path = GetString(input, "file_path");
		if (path.Length == 0)
			path = GetString(input, "filePath");
		if (path.Length == 0)
			path = GetString(input, "target_file");
		return GetFileName(path.Length > 0 ? path : GetString(input, "path"));
	}

	public static string GetFileName(string path)
	{
		// Both separator styles can occur in the same message, regardless of the host OS.
		string trimmed = path.TrimEnd('\\', '/');
		int separator = trimmed.AsSpan().LastIndexOfAny('\\', '/');
		return trimmed[(separator + 1)..];
	}

	public static AgentToolKind ClassifySharedTool(string name) => name.ToLowerInvariant() switch
	{
		"edit" or "multiedit" or "write" or "notebookedit" or "apply_patch" or "patch" or "write_file" or "replace" or "replace_file_content" => AgentToolKind.Editing,
		"bash" or "shell" or "exec_command" or "powershell" or "local_shell" or "terminal" or "command" or "run_command" => AgentToolKind.Command,
		"read" or "read_file" or "view_file" => AgentToolKind.Reading,
		"grep" or "glob" or "ls" or "search_files" or "find" or "rg" => AgentToolKind.Searching,
		"webfetch" or "websearch" or "web_search" or "web_extract" or "search_web" => AgentToolKind.Web,
		"task" or "agent" or "delegate_task" or "subagent" => AgentToolKind.Subagent,
		"todowrite" or "todo" or "plan" => AgentToolKind.Planning,
		_ => AgentToolKind.Other
	};
}
