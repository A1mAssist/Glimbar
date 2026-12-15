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
		return GetFileName(path.Length > 0 ? path : GetString(input, "path"));
	}

	public static string GetFileName(string path)
	{
		// Both separator styles can occur in the same message, regardless of the host OS.
		string trimmed = path.TrimEnd('\\', '/');
		int separator = trimmed.AsSpan().LastIndexOfAny('\\', '/');
		return trimmed[(separator + 1)..];
	}

	public static AgentToolKind ClassifySharedTool(string name) => name switch
	{
		"Edit" or "MultiEdit" or "Write" or "NotebookEdit" or "apply_patch" or "patch" or "write_file" => AgentToolKind.Editing,
		"Bash" or "shell" or "exec_command" or "PowerShell" or "local_shell" or "terminal" => AgentToolKind.Command,
		"Read" or "read_file" => AgentToolKind.Reading,
		"Grep" or "Glob" or "LS" or "search_files" => AgentToolKind.Searching,
		"WebFetch" or "WebSearch" or "web_search" or "web_extract" => AgentToolKind.Web,
		"Task" or "Agent" or "delegate_task" => AgentToolKind.Subagent,
		"TodoWrite" or "todo" => AgentToolKind.Planning,
		_ => AgentToolKind.Other
	};
}
