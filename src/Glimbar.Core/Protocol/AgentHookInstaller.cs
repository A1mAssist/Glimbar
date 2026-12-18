using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

public static class AgentHookInstaller
{
	public static readonly IReadOnlyList<(string Event, string? Matcher)> ClaudeHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
	{
		("UserPromptSubmit", null),
		("PreToolUse", "*"),
		("PostToolUse", "*"),
		("PostToolUseFailure", "*"),
		("PermissionRequest", "*"),
		("PermissionDenied", "*"),
		("Notification", null),
		("Elicitation", null),
		("ElicitationResult", null),
		("Stop", null),
		("StopFailure", null),
		("SessionEnd", null)
	});

	public static readonly IReadOnlyList<(string Event, string? Matcher)> CodexHookEvents = Array.AsReadOnly(new (string Event, string? Matcher)[]
	{
		("UserPromptSubmit", null),
		("PreToolUse", "*"),
		("PostToolUse", "*"),
		("PermissionRequest", "*"),
		("Stop", null),
		("Interrupt", null),
		("SessionEnd", null)
	});

	private static readonly (string Event, string? Matcher)[] GeminiHookEvents =
	[
		("SessionStart", null),
		("BeforeAgent", null),
		("BeforeTool", null),
		("Notification", null),
		("AfterAgent", null),
		("SessionEnd", null)
	];

	private static readonly (string Event, string? Matcher)[] QwenHookEvents =
	[
		("SessionStart", null),
		("UserPromptSubmit", null),
		("PreToolUse", null),
		("PostToolUse", null),
		("PostToolUseFailure", null),
		("PermissionRequest", null),
		("Notification", null),
		("Stop", null),
		("StopFailure", null),
		("SessionEnd", null)
	];

	private static readonly string[] CopilotHookEvents =
	[
		"sessionStart",
		"sessionEnd",
		"userPromptSubmitted",
		"preToolUse",
		"postToolUse",
		"postToolUseFailure",
		"permissionRequest",
		"notification",
		"agentStop",
		"errorOccurred"
	];

	private static readonly string[] ZCodeHookEvents =
	[
		"SessionStart",
		"UserPromptSubmit",
		"PreToolUse",
		"PermissionRequest",
		"PostToolUse",
		"PostToolUseFailure",
		"Stop"
	];

	private static readonly JsonDocumentOptions _jsonOptions = new JsonDocumentOptions
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		AllowDuplicateProperties = false
	};

	public const string AntigravityHookKey = "glimbar";

	private const string AgentHost = "http://127.0.0.1:";
	private const string DeepSeekBeginMarker = "# glimbar:deepseek:begin";
	private const string DeepSeekEndMarker = "# glimbar:deepseek:end";
	private const string KikiBeginMarker = "# glimbar:kiki:begin";
	private const string KikiEndMarker = "# glimbar:kiki:end";
	private const string KimiCodeBeginMarker = "# glimbar:kimicode:begin";
	private const string KimiCodeEndMarker = "# glimbar:kimicode:end";

	private static readonly string[] KikiHookEvents =
	[
		"SessionStart",
		"SessionEnd",
		"TurnStarted",
		"PreToolUse",
		"PostToolUse",
		"PostToolUseFailure",
		"PermissionRequest",
		"PermissionResult",
		"Stop",
		"StopFailure",
		"Interrupt"
	];

	private enum KikiHookShape
	{
		None,
		Legacy,
		V2,
		Unsupported
	}

	public static string BuildAgentUrl(int port, AgentKind agent)
	{
		return $"{AgentHost}{port}/agent?source={GetAgentKey(agent)}";
	}

	// Only a candidate port. Callers must compare the entire entry with the generated template.
	internal static bool TryReadPort(string value, out int port)
	{
		port = 0;
		int host = value.IndexOf(AgentHost, StringComparison.Ordinal);
		if (host < 0)
			return false;
		ReadOnlySpan<char> address = value.AsSpan(host + AgentHost.Length);
		int slash = address.IndexOf('/');
		return slash is > 0 and <= 5 && int.TryParse(address[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out port)
			&& port is > 0 and <= 65535;
	}

	public static string GetAgentKey(AgentKind agent)
	{
		return agent switch
		{
			AgentKind.Claude => "claude",
			AgentKind.Codex => "codex",
			AgentKind.Antigravity => "antigravity",
			AgentKind.OhMyPi => "omp",
			AgentKind.DeepSeekHarness => "deepseek",
			AgentKind.OpenCode => "opencode",
			AgentKind.ZCode => "zcode",
			AgentKind.Pi => "pi",
			AgentKind.Kiki => "kiki",
			AgentKind.Gemini => "gemini",
			AgentKind.Copilot => "copilot",
			AgentKind.QwenCode => "qwen",
			AgentKind.KimiCode => "kimicode",
			AgentKind.Custom => "custom",
			_ => "custom",
		};
	}

	private static string SerializeJson(JsonObject root, string originalText)
	{
		string text = (originalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
		JsonSerializerOptions options = new JsonSerializerOptions
		{
			WriteIndented = true,
			NewLine = text,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
		};
		string text2 = root.ToJsonString(options);
		if (originalText.Length != 0 && !originalText.EndsWith('\n'))
		{
			return text2;
		}
		return text2 + text;
	}

	public static bool HasJsonComments(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		try
		{
			Utf8JsonReader utf8JsonReader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
			{
				CommentHandling = JsonCommentHandling.Allow,
				AllowTrailingCommas = true
			});
			while (utf8JsonReader.Read())
			{
				if (utf8JsonReader.TokenType == JsonTokenType.Comment)
				{
					return true;
				}
			}
			return false;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static string? AddClaudeHooks(string configText, int port) => EditJson(configText, AgentKind.Claude, port);
	public static string? AddCodexHooks(string configText, int port) => EditJson(configText, AgentKind.Codex, port);
	public static string? AddAntigravityHooks(string text, int port) => EditJson(text, AgentKind.Antigravity, port);
	public static string? AddGeminiHooks(string text, int port) => EditJson(text, AgentKind.Gemini, port);
	public static string? AddQwenHooks(string text, int port) => EditJson(text, AgentKind.QwenCode, port);
	public static string? RemoveClaudeHooks(string text) => EditJson(text, AgentKind.Claude, null);
	public static string? RemoveCodexHooks(string text) => EditJson(text, AgentKind.Codex, null);
	public static string? RemoveAntigravityBlock(string text) => EditJson(text, AgentKind.Antigravity, null);
	public static string? RemoveGeminiHooks(string text) => EditJson(text, AgentKind.Gemini, null);
	public static string? RemoveQwenHooks(string text) => EditJson(text, AgentKind.QwenCode, null);
	public static bool HasClaudeHooks(string text) => HasHooks(text, AgentKind.Claude);
	public static bool HasCodexHooks(string text) => HasHooks(text, AgentKind.Codex);
	public static bool HasAntigravityBlock(string text) => HasHooks(text, AgentKind.Antigravity);
	public static bool HasGeminiHooks(string text) => HasHooks(text, AgentKind.Gemini);
	public static bool HasQwenHooks(string text) => HasHooks(text, AgentKind.QwenCode);
	public static string? AddZCodeHooks(string text, int port) => EditZCodeJson(text, port);
	public static string? RemoveZCodeHooks(string text) => EditZCodeJson(text, null);
	public static bool HasZCodeHooks(string text) => HasZCodeHooksCore(text);

	public static string BuildCodexCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.Codex) + "\"";
	}

	public static string BuildAntigravityCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.Antigravity) + "\"";
	}

	public static string BuildZCodeCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, AgentKind.ZCode) + "\"";
	}

	public static string BuildGeminiCommand(int port)
	{
		return "curl.exe -s -m 2 --data-binary '@-' '" + BuildAgentUrl(port, AgentKind.Gemini) + "' 2>&1 | Out-Null; exit 0";
	}

	private static string BuildSilentAgentCommand(int port, AgentKind agent)
	{
		return "curl.exe -s -m 2 --data-binary \"@-\" \"" + BuildAgentUrl(port, agent) + "\" >nul 2>nul || exit /b 0";
	}

	private static string BuildCmdAgentCommand(int port, AgentKind agent, string extraQuery = "")
	{
		string url = BuildAgentUrl(port, agent) + extraQuery;
		return "curl.exe -s -m 2 --data-binary @- " + url.Replace("&", "^&", StringComparison.Ordinal) + " >nul 2>nul || exit /b 0";
	}

	public static string BuildKikiCommand(int port)
	{
		return BuildSilentAgentCommand(port, AgentKind.Kiki);
	}

	public static string? AddKikiHooks(string text, int port)
	{
		return AddTomlHooks(text, port, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true);
	}

	public static string? RemoveKikiHooks(string text) => RemoveTomlHooks(text, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true);

	public static bool HasKikiHooks(string text) => TryLocateTomlHooksBlock(text, AgentKind.Kiki, KikiBeginMarker, KikiEndMarker, allowV2: true, out _, out _, out _);

	public static string? AddKimiCodeHooks(string text, int port)
	{
		return AddTomlHooks(text, port, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false);
	}

	public static string? RemoveKimiCodeHooks(string text) => RemoveTomlHooks(text, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false);

	public static bool HasKimiCodeHooks(string text) => TryLocateTomlHooksBlock(text, AgentKind.KimiCode, KimiCodeBeginMarker, KimiCodeEndMarker, allowV2: false, out _, out _, out _);

	private static JsonObject CreateCopilotHook(int port, string eventName)
	{
		return new JsonObject
		{
			["type"] = "command",
			["exec"] = "cmd.exe",
			["args"] = new JsonArray("/d", "/s", "/c", BuildCmdAgentCommand(port, AgentKind.Copilot, "&event=" + eventName)),
			["timeoutSec"] = 5
		};
	}

	private static bool IsGeneratedCopilotHook(JsonNode? node, string eventName, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["args"] is JsonArray { Count: 4 } args
			&& args[3] is JsonValue commandNode && commandNode.TryGetValue<string>(out string? command)
			&& TryReadPort(command, out port)
			&& hook["timeoutSec"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateCopilotHook(port, eventName));
	}

	public static string BuildCopilotHooks(int port)
	{
		var root = new JsonObject { ["version"] = 1 };
		var hooks = new JsonObject();
		root.Add("hooks", hooks);
		foreach (string eventName in CopilotHookEvents)
		{
			hooks.Add(eventName, new JsonArray(CreateCopilotHook(port, eventName)));
		}
		return SerializeJson(root, "\n");
	}

	public static bool HasCopilotHooks(string text)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(text))
				return false;
			var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
			if (root == null
				|| root["version"] is not JsonValue versionNode || !versionNode.TryGetValue<int>(out int version) || version != 1
				|| root["hooks"] is not JsonObject hooks || hooks.Count != CopilotHookEvents.Length)
				return false;
			int? port = null;
			foreach (string eventName in CopilotHookEvents)
			{
				if (hooks[eventName] is not JsonArray { Count: 1 } entries
					|| !IsGeneratedCopilotHook(entries[0], eventName, out int eventPort)
					|| (port.HasValue && port.Value != eventPort))
					return false;
				port = eventPort;
			}
			return port.HasValue
				&& JsonNode.DeepEquals(root, JsonNode.Parse(BuildCopilotHooks(port.Value), documentOptions: _jsonOptions));
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	public static string BuildOhMyPiBridge(int port)
	{
		const string template = """
		/* glimbar-agent:omp:managed */
		const endpoint = "__ENDPOINT__";
		let lastSessionId = "";
		function pickToolInput(input) {
			const picked = {};
			if (!input || typeof input !== "object") return picked;
			for (const key of ["file_path", "filePath", "target_file", "path"]) {
				if (typeof input[key] === "string") picked[key] = input[key];
			}
			return picked;
		}
		function report(name, ctx, extra = {}, sessionIdOverride = "") {
			try {
				const sessionId = String(sessionIdOverride || ctx?.sessionManager?.getSessionId?.() || "");
				if (!sessionId) return Promise.resolve();
				const body = JSON.stringify({ hook_event_name: name, session_id: sessionId, cwd: String(ctx?.cwd ?? ""), ...extra });
				const controller = new AbortController();
				const timer = setTimeout(() => controller.abort(), 1500);
				if (typeof timer.unref === "function") timer.unref();
				return fetch(endpoint, { method: "POST", headers: { "content-type": "application/json" }, body, signal: controller.signal })
					.catch(() => {})
					.finally(() => clearTimeout(timer));
			} catch {
				return Promise.resolve();
			}
		}
		export default function glimbarAgent(pi) {
			const send = (name, event, ctx, extra = {}) => {
				const sessionId = String(ctx?.sessionManager?.getSessionId?.() ?? "");
				lastSessionId = sessionId;
				report(name, ctx, extra);
			};
			pi.on("session_start", (_event, ctx) => send("SessionStart", _event, ctx));
			pi.on("session_switch", (_event, ctx) => {
				const nextId = String(ctx?.sessionManager?.getSessionId?.() ?? "");
				if (nextId && lastSessionId && nextId !== lastSessionId) report("SessionEnd", ctx, {}, lastSessionId);
				send("SessionStart", _event, ctx);
			});
			pi.on("agent_start", (event, ctx) => send("UserPromptSubmit", event, ctx));
			pi.on("tool_call", (event, ctx) => send("PreToolUse", event, ctx, { tool_name: event?.toolName ?? "", tool_input: pickToolInput(event?.input) }));
			pi.on("tool_result", (event, ctx) => send(event?.isError ? "PostToolUseFailure" : "PostToolUse", event, ctx, { tool_name: event?.toolName ?? "" }));
			pi.on("tool_approval_requested", (event, ctx) => send("PermissionRequest", event, ctx, { tool_name: event?.toolName ?? "" }));
			pi.on("tool_approval_resolved", (event, ctx) => send("PostToolUse", event, ctx, { tool_name: event?.toolName ?? "" }));
			pi.on("agent_end", (event, ctx) => {
				if (!event?.willContinue && !event?.awaitingAsyncWork) send("Stop", event, ctx);
			});
			pi.on("session_shutdown", (_event, ctx) => report("SessionEnd", ctx));
		}
		""";
		return template.Replace("__ENDPOINT__", BuildAgentUrl(port, AgentKind.OhMyPi), StringComparison.Ordinal);
	}

	public static string BuildPiBridge(int port)
	{
		const string template = """
		/* glimbar-agent:pi:managed */
		const endpoint = "__ENDPOINT__";
		let lastOutcome = "";
		function pickToolInput(input) {
			const picked = {};
			if (!input || typeof input !== "object") return picked;
			for (const key of ["file_path", "filePath", "target_file", "path"]) {
				if (typeof input[key] === "string") picked[key] = input[key];
			}
			return picked;
		}
		function report(name, ctx, extra = {}) {
			try {
				const sessionId = String(ctx?.sessionManager?.getSessionId?.() ?? "");
				if (!sessionId) return Promise.resolve();
				const cwd = String(ctx?.cwd ?? ctx?.sessionManager?.getCwd?.() ?? "");
				const body = JSON.stringify({ hook_event_name: name, session_id: sessionId, cwd, ...extra });
				const controller = new AbortController();
				const timer = setTimeout(() => controller.abort(), 1500);
				if (typeof timer.unref === "function") timer.unref();
				return fetch(endpoint, { method: "POST", headers: { "content-type": "application/json" }, body, signal: controller.signal })
					.catch(() => {})
					.finally(() => clearTimeout(timer));
			} catch {
				return Promise.resolve();
			}
		}
		export default function glimbarAgent(pi) {
			const send = (name, ctx, extra = {}) => { report(name, ctx, extra); };
			pi.on("session_start", (_event, ctx) => {
				lastOutcome = "";
				send("SessionStart", ctx);
			});
			pi.on("session_shutdown", (event, ctx) => {
				if (event?.reason !== "reload") send("SessionEnd", ctx);
			});
			pi.on("agent_start", (_event, ctx) => {
				lastOutcome = "";
				send("UserPromptSubmit", ctx);
			});
			pi.on("turn_end", (event) => {
				lastOutcome = String(event?.outcome ?? "");
			});
			pi.on("tool_execution_start", (event, ctx) => send("PreToolUse", ctx, {
				tool_name: String(event?.toolName ?? ""),
				tool_input: pickToolInput(event?.args)
			}));
			pi.on("tool_execution_end", (event, ctx) => send(
				event?.isError ? "PostToolUseFailure" : "PostToolUse",
				ctx,
				{ tool_name: String(event?.toolName ?? "") }
			));
			pi.on("ui_prompt_start", (event, ctx) => send("InputRequested", ctx, {
				detail: String(event?.title ?? ""),
				input_kind: String(event?.kind ?? "")
			}));
			pi.on("ui_prompt_end", (_event, ctx) => send(ctx?.isIdle?.() ? "Idle" : "Working", ctx));
			pi.on("agent_settled", (event, ctx) => {
				if (event?.aborted) return send("Idle", ctx);
				return send(lastOutcome === "error" ? "StopFailure" : "Stop", ctx);
			});
		}
		""";
		return template.Replace("__ENDPOINT__", BuildAgentUrl(port, AgentKind.Pi), StringComparison.Ordinal);
	}

	public static string BuildDeepSeekBridge(int port)
	{
		const string template = """
		/* glimbar-agent:deepseek:managed */
		const defaultEndpoint = "__ENDPOINT__";
		export const name = "glimbar-agent";
		export function apply(ctx, config) {
			const endpoint = String(config?.url ?? defaultEndpoint);
			const failed = new Set();
			const pickToolInput = (input) => {
				const picked = {};
				if (!input || typeof input !== "object") return picked;
				for (const key of ["file_path", "filePath", "target_file", "path"]) {
					if (typeof input[key] === "string") picked[key] = input[key];
				}
				return picked;
			};
			const sessionIdOf = (agent) => String(agent?.id ?? agent?.session?.header?.id ?? "");
			const send = (agent, event, extra = {}) => {
				try {
					const sessionId = sessionIdOf(agent);
					if (!sessionId) return;
					let cwd = "";
					try {
						cwd = String(ctx.workingDirectory?.get?.(agent.session) ?? agent?.session?.header?.cwd ?? "");
					} catch {}
					const body = JSON.stringify({ hook_event_name: event, session_id: sessionId, cwd, ...extra });
					const controller = new AbortController();
					const timer = setTimeout(() => controller.abort(), 1500);
					if (typeof timer.unref === "function") timer.unref();
					void fetch(endpoint, { method: "POST", headers: { "content-type": "application/json" }, body, signal: controller.signal })
						.catch(() => {})
						.finally(() => clearTimeout(timer));
				} catch {}
			};
			const on = (event, handler) => {
				try { ctx.on(event, handler); } catch {}
			};
			on("agent/created", ({ agent }) => send(agent, "SessionStart"));
			on("agent/error", ({ agent, error }) => {
				const sessionId = sessionIdOf(agent);
				if (sessionId) failed.add(sessionId);
				send(agent, "StopFailure", { error: String(error?.message ?? error?.code ?? error?.name ?? error ?? "Error") });
			});
			on("agent/status", ({ agent, status }) => {
				const sessionId = sessionIdOf(agent);
				if (status === "running") {
					if (sessionId) failed.delete(sessionId);
					send(agent, "UserPromptSubmit");
				} else if (!failed.has(sessionId)) {
					send(agent, "Stop");
				}
			});
			on("agent/disposed", ({ agent }) => {
				const sessionId = sessionIdOf(agent);
				if (sessionId) failed.delete(sessionId);
				send(agent, "SessionEnd");
			});
			on("approval/request", async (request, next) => {
				try { send(request?.agent, "PermissionRequest", { tool_name: request?.toolName ?? "" }); } catch {}
				return next();
			});
			on("tools/pre-execute", async (exec, next) => {
				try { send(exec?.agent, "PreToolUse", { tool_name: exec?.name ?? "", tool_input: pickToolInput(exec?.arguments) }); } catch {}
				return next();
			});
			on("tools/result", (exec, result) => {
				try { send(exec?.agent, result?.isError ? "PostToolUseFailure" : "PostToolUse", { tool_name: exec?.name ?? "" }); } catch {}
			});
		}
		""";
		return template.Replace("__ENDPOINT__", BuildAgentUrl(port, AgentKind.DeepSeekHarness), StringComparison.Ordinal);
	}

	public static string BuildOpenCodeBridge(int port)
	{
		const string template = """
		/* glimbar-agent:opencode:managed */
		const endpoint = "__ENDPOINT__";
		const sessionCwds = new Map();
		const pendingPermissions = new Map();
		export default {
			id: "glimbar-agent",
			async setup(ctx) {
				const fallbackCwd = String(ctx?.location?.directory ?? "");
				const pickToolInput = (input) => {
					const picked = {};
					if (!input || typeof input !== "object") return picked;
					for (const key of ["file_path", "filePath", "target_file", "path"]) {
						if (typeof input[key] === "string") picked[key] = input[key];
					}
					return picked;
				};
				const report = (name, sessionID, extra = {}) => {
					try {
						const id = String(sessionID ?? "");
						if (!id) return;
						const cwd = String(sessionCwds.get(id) ?? fallbackCwd ?? "");
						const body = JSON.stringify({ hook_event_name: name, session_id: id, cwd, ...extra });
						const controller = new AbortController();
						const timer = setTimeout(() => controller.abort(), 1500);
						if (typeof timer.unref === "function") timer.unref();
						void fetch(endpoint, { method: "POST", headers: { "content-type": "application/json" }, body, signal: controller.signal })
							.catch(() => {})
							.finally(() => clearTimeout(timer));
					} catch {}
				};
				const registrations = [];
				const register = async (make) => {
					try {
						const registration = await make();
						if (registration) registrations.push(registration);
					} catch {}
				};
				await register(() => ctx.session.hook("prompt", (event) => report("UserPromptSubmit", event?.sessionID)));
				await register(() => ctx.tool.hook("execute.before", (event) => report("PreToolUse", event?.sessionID, { tool_name: event?.tool ?? "", tool_input: pickToolInput(event?.input) })));
				await register(() => ctx.tool.hook("execute.after", (event) => {
					const id = String(event?.sessionID ?? "");
					pendingPermissions.delete(id);
					report(event?.status === "error" ? "PostToolUseFailure" : "PostToolUse", id, { tool_name: event?.tool ?? "" });
				}));
				await register(() => ctx.permission.hook("evaluate", (event) => {
					if (event?.effect !== "ask") return;
					const id = String(event?.sessionID ?? "");
					if (id) pendingPermissions.set(id, true);
					report("PermissionRequest", id, { tool_name: event?.action ?? "" });
				}));
				await register(() => ctx.session.hook("experimental.idle", (event) => {
					if (!Array.isArray(event?.background) || event.background.length === 0) report("Stop", event?.sessionID);
				}));
				const abort = new AbortController();
				const pump = async () => {
					try {
						for await (const event of ctx.event.subscribe({
							types: ["session.created", "session.deleted", "session.execution.failed", "session.execution.interrupted", "permission.replied"],
							signal: abort.signal
						})) {
							try {
								const data = event?.data;
								const id = String(data?.sessionID ?? event?.sessionID ?? event?.properties?.sessionID ?? "");
								if (!id) continue;
								if (event.type === "session.created") {
									const directory = String(data?.location?.directory ?? event?.location?.directory ?? event?.properties?.location?.directory ?? "");
									if (directory) sessionCwds.set(id, directory);
									report("SessionStart", id);
								} else if (event.type === "session.deleted") {
									report("SessionEnd", id);
									sessionCwds.delete(id);
									pendingPermissions.delete(id);
								} else if (event.type === "session.execution.failed") {
									const error = data?.error ?? event?.error ?? event?.properties?.error;
									pendingPermissions.delete(id);
									report("StopFailure", id, { error: String(error?.message ?? error?.type ?? error?.name ?? "Error") });
								} else if (event.type === "session.execution.interrupted") {
									pendingPermissions.delete(id);
									report("Interrupted", id);
								} else if (event.type === "permission.replied") {
									if (!pendingPermissions.delete(id)) continue;
									report(data?.reply === "reject" ? "PostToolUseFailure" : "PostToolUse", id);
								}
							} catch {}
						}
					} catch {}
				};
				void pump();
				return async () => {
					abort.abort();
					for (const registration of registrations) {
						try { await registration?.dispose?.(); } catch {}
					}
					sessionCwds.clear();
					pendingPermissions.clear();
				};
			}
		};
		""";
		return template.Replace("__ENDPOINT__", BuildAgentUrl(port, AgentKind.OpenCode), StringComparison.Ordinal);
	}

	public static bool IsManagedBridge(string text, AgentKind agent)
	{
		if (string.IsNullOrEmpty(text))
			return false;
		string marker = agent switch
		{
			AgentKind.OhMyPi => "/* glimbar-agent:omp:managed */",
			AgentKind.DeepSeekHarness => "/* glimbar-agent:deepseek:managed */",
			AgentKind.OpenCode => "/* glimbar-agent:opencode:managed */",
			AgentKind.Pi => "/* glimbar-agent:pi:managed */",
			_ => ""
		};
		return marker.Length > 0
			&& text.StartsWith(marker, StringComparison.Ordinal)
			&& text.Contains("/agent?source=" + GetAgentKey(agent), StringComparison.Ordinal);
	}

	public static string? AddDeepSeekPlugin(string text, string pluginUrl, int port)
	{
		if (string.IsNullOrWhiteSpace(pluginUrl) || pluginUrl.IndexOfAny(['\r', '\n', '\0']) >= 0 || port is <= 0 or > 65535)
			return null;
		string? existing = RemoveDeepSeekBlock(text);
		if (existing == null)
			return null;
		string newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		string block = BuildDeepSeekBlock(pluginUrl, port, newline);
		if (TryFindEmptyYamlSequence(existing, out int tokenIndex))
		{
			return existing[..tokenIndex] + block + existing[(tokenIndex + 2)..];
		}
		if (!IsEmptyOrYamlSequence(existing))
			return null;
		if (existing.Length == 0)
			return block;
		string separator = existing.EndsWith('\n') ? "" : newline;
		return existing + separator + block;
	}

	public static string? RemoveDeepSeekPlugin(string text) => RemoveDeepSeekBlock(text);

	public static bool HasDeepSeekPlugin(string text)
	{
		return TryLocateDeepSeekBlock(text, out _, out _, out _);
	}

	private static JsonObject CreateHook(AgentKind agent, int port)
	{
		if (agent == AgentKind.Claude)
			return new JsonObject { ["type"] = "http", ["url"] = BuildAgentUrl(port, agent), ["timeout"] = 3 };
		if (agent == AgentKind.Gemini)
		{
			return new JsonObject
			{
				["name"] = "glimbar",
				["type"] = "command",
				["command"] = BuildGeminiCommand(port),
				["timeout"] = 5000
			};
		}
		if (agent == AgentKind.QwenCode)
		{
			return new JsonObject
			{
				["name"] = "glimbar",
				["type"] = "command",
				["command"] = "cmd.exe",
				["args"] = new JsonArray("/d", "/s", "/c", BuildCmdAgentCommand(port, agent)),
				["timeout"] = 3
			};
		}
		string command = agent == AgentKind.Codex ? BuildCodexCommand(port) : BuildAntigravityCommand(port);
		return new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = 3 };
	}

	private static JsonObject CreateAntigravityBlock(int port)
	{
		return new JsonObject
		{
			["PreInvocation"] = new JsonArray(CreateHook(AgentKind.Antigravity, port)),
			["PostToolUse"] = new JsonArray(new JsonObject
			{
				["matcher"] = "*",
				["hooks"] = new JsonArray(CreateHook(AgentKind.Antigravity, port))
			}),
			["Stop"] = new JsonArray(CreateHook(AgentKind.Antigravity, port))
		};
	}

	private static bool IsGeneratedHook(JsonNode? node, AgentKind agent, out int port)
	{
		port = 0;
		if (node is not JsonObject hook)
			return false;
		string? value;
		if (agent == AgentKind.QwenCode)
		{
			if (hook["args"] is not JsonArray { Count: 4 } args || args[3] is not JsonValue arg)
				return false;
			arg.TryGetValue(out value);
		}
		else
		{
			string field = agent == AgentKind.Claude ? "url" : "command";
			if (hook[field] is not JsonValue target || !target.TryGetValue(out value))
				return false;
		}
		return value != null && TryReadPort(value, out port) && HasIntegerTimeout(hook)
			&& JsonNode.DeepEquals(hook, CreateHook(agent, port));
	}

	// DeepEquals alone treats 3.0 and 3 as the same number.
	private static bool HasIntegerTimeout(JsonNode hook) => hook["timeout"] is JsonValue timeout && timeout.TryGetValue<int>(out _);

	private static bool IsGeneratedBlock(JsonNode? node)
	{
		return node is JsonObject block && block["PreInvocation"] is JsonArray { Count: 1 } first
			&& IsGeneratedHook(first[0], AgentKind.Antigravity, out int port)
			&& JsonNode.DeepEquals(block, CreateAntigravityBlock(port))
			&& HasIntegerTimeout(block["PostToolUse"]![0]!["hooks"]![0]!) && HasIntegerTimeout(block["Stop"]![0]!);
	}

	private static IReadOnlyList<(string Event, string? Matcher)> EventsFor(AgentKind agent) => agent switch
	{
		AgentKind.Claude => ClaudeHookEvents,
		AgentKind.Gemini => GeminiHookEvents,
		AgentKind.QwenCode => QwenHookEvents,
		_ => CodexHookEvents
	};

	private static bool MatchesGroup(JsonObject group, string? matcher) => matcher == null
		? group.Count == 1
		: group.Count == 2 && group["matcher"] is JsonValue value && value.TryGetValue<string>(out var name) && name == matcher;

	private static bool PruneHooks(JsonObject root, AgentKind agent)
	{
		if (agent == AgentKind.Antigravity)
			return IsGeneratedBlock(root[AntigravityHookKey]) && root.Remove(AntigravityHookKey);
		if (root["hooks"] is not JsonObject events)
			return false;

		bool changed = false;
		foreach (var (name, matcher) in EventsFor(agent))
		{
			if (events[name] is not JsonArray { Count: > 0 } groups)
				continue;
			for (int i = groups.Count - 1; i >= 0; --i)
			{
				if (groups[i] is not JsonObject group || !MatchesGroup(group, matcher)
					|| group["hooks"] is not JsonArray { Count: > 0 } hooks)
					continue;
				for (int j = hooks.Count - 1; j >= 0; --j)
				{
					if (!IsGeneratedHook(hooks[j], agent, out _))
						continue;
					hooks.RemoveAt(j);
					changed = true;
				}
				if (hooks.Count == 0)
					groups.RemoveAt(i);
			}
			if (groups.Count == 0)
				events.Remove(name);
		}
		if (changed && events.Count == 0)
			root.Remove("hooks");
		return changed;
	}

	private static bool AddHooks(JsonObject root, AgentKind agent, int port)
	{
		if (agent == AgentKind.Antigravity)
		{
			if (root.ContainsKey(AntigravityHookKey))
				return false;
			root.Add(AntigravityHookKey, CreateAntigravityBlock(port));
			return true;
		}
		var events = (JsonObject)(root["hooks"] ??= new JsonObject());
		bool added = false;
		foreach (var (name, matcher) in EventsFor(agent))
		{
			// After populating an explicit [] we could no longer tell it from a newly
			// created event on disconnect. Leave that user's empty slot untouched.
			if (events[name] is JsonArray { Count: 0 })
				continue;
			var groups = (JsonArray)(events[name] ??= new JsonArray());
			var group = new JsonObject();
			if (matcher != null)
				group.Add("matcher", matcher);
			group.Add("hooks", new JsonArray(CreateHook(agent, port)));
			groups.Add(group);
			added = true;
		}
		return added;
	}

	private static JsonObject? ParseJson(string text, AgentKind agent)
	{
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
		if (root == null || agent == AgentKind.Antigravity || !root.ContainsKey("hooks"))
			return root;
		if (root["hooks"] is not JsonObject events)
			return null;
		foreach (var (name, _) in EventsFor(agent))
		{
			if (events.TryGetPropertyValue(name, out var value) && value is not JsonArray)
				return null;
		}
		return root;
	}

	// JsonNode can discover malformed escapes lazily. Invalid UTF-16 is reported
	// by the string overload of Parse as a wrapped encoding exception.
	private static bool IsJsonInputError(Exception error) => error is JsonException or InvalidOperationException
		or ArgumentException { InnerException: EncoderFallbackException };

	private static bool HasHooks(string text, AgentKind agent)
	{
		try
		{
			return ParseJson(text, agent) is { } root && PruneHooks(root, agent);
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	private static string? EditJson(string text, AgentKind agent, int? port)
	{
		try
		{
			var root = ParseJson(text, agent);
			if (root == null)
				return port == null ? text : null;
			if (!PruneHooks(root, agent) && port == null)
				return text;
			if (HasJsonComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddHooks(root, agent, number))
				return null;
			string updated = SerializeJson(root, text);
			return JsonNode.DeepEquals(root, ParseJson(updated, agent)) ? updated : null;
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return port == null ? text : null;
		}
	}

	private static JsonObject CreateZCodeHook(int port)
	{
		return new JsonObject
		{
			["type"] = "command",
			["command"] = BuildZCodeCommand(port),
			["timeoutMs"] = 3000
		};
	}

	private static bool IsGeneratedZCodeHook(JsonNode? node, out int port)
	{
		port = 0;
		return node is JsonObject hook
			&& hook["type"] is JsonValue type && type.TryGetValue<string>(out var kind) && kind == "command"
			&& hook["command"] is JsonValue command && command.TryGetValue<string>(out var value)
			&& TryReadPort(value, out port)
			&& hook["timeoutMs"] is JsonValue timeout && timeout.TryGetValue<int>(out _)
			&& JsonNode.DeepEquals(hook, CreateZCodeHook(port));
	}

	private static JsonObject? ParseZCodeJson(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return new JsonObject();
		var root = JsonNode.Parse(text, documentOptions: _jsonOptions) as JsonObject;
		if (root == null)
			return null;
		if (!root.TryGetPropertyValue("hooks", out var hooksNode))
			return root;
		if (hooksNode is not JsonObject hooks)
			return null;
		if (hooks.TryGetPropertyValue("enabled", out var enabledNode)
			&& (enabledNode is not JsonValue enabled || !enabled.TryGetValue<bool>(out _)))
			return null;
		if (!hooks.TryGetPropertyValue("events", out var eventsNode))
			return root;
		if (eventsNode is not JsonObject events)
			return null;
		foreach (string name in ZCodeHookEvents)
		{
			if (events.TryGetPropertyValue(name, out var groups) && groups is not JsonArray)
				return null;
		}
		return root;
	}

	private static bool PruneZCodeHooks(JsonObject root)
	{
		if (root["hooks"] is not JsonObject hooks || hooks["events"] is not JsonObject events)
			return false;
		bool changed = false;
		foreach (string name in ZCodeHookEvents)
		{
			if (events[name] is not JsonArray { Count: > 0 } groups)
				continue;
			for (int i = groups.Count - 1; i >= 0; --i)
			{
				if (groups[i] is not JsonObject group || group["hooks"] is not JsonArray { Count: > 0 } entries)
					continue;
				for (int j = entries.Count - 1; j >= 0; --j)
				{
					if (!IsGeneratedZCodeHook(entries[j], out _))
						continue;
					entries.RemoveAt(j);
					changed = true;
				}
				if (entries.Count == 0)
					groups.RemoveAt(i);
			}
			if (groups.Count == 0)
				events.Remove(name);
		}
		if (changed && events.Count == 0)
			hooks.Remove("events");
		if (changed && hooks.Count == 1 && hooks["enabled"] is not null)
			root.Remove("hooks");
		return changed;
	}

	private static bool AddZCodeHooksToRoot(JsonObject root, int port)
	{
		JsonObject hooks;
		if (root.TryGetPropertyValue("hooks", out var existingHooks))
		{
			if (existingHooks is not JsonObject typedHooks)
				return false;
			hooks = typedHooks;
		}
		else
		{
			hooks = new JsonObject();
			root.Add("hooks", hooks);
		}
		if (hooks["enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out bool isEnabled) && !isEnabled)
			return false;
		hooks["enabled"] = true;
		JsonObject events;
		if (hooks.TryGetPropertyValue("events", out var existingEvents))
		{
			if (existingEvents is not JsonObject typedEvents)
				return false;
			events = typedEvents;
		}
		else
		{
			events = new JsonObject();
			hooks.Add("events", events);
		}
		bool added = false;
		foreach (string name in ZCodeHookEvents)
		{
			if (events[name] is JsonArray { Count: 0 })
				continue;
			JsonArray groups;
			if (events.TryGetPropertyValue(name, out var existingGroups))
			{
				if (existingGroups is not JsonArray typedGroups)
					return false;
				groups = typedGroups;
			}
			else
			{
				groups = new JsonArray();
				events.Add(name, groups);
			}
			groups.Add(new JsonObject { ["hooks"] = new JsonArray(CreateZCodeHook(port)) });
			added = true;
		}
		return added;
	}

	private static bool HasZCodeHooksCore(string text)
	{
		try
		{
			return ParseZCodeJson(text) is { } root && PruneZCodeHooks(root);
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return false;
		}
	}

	private static string? EditZCodeJson(string text, int? port)
	{
		try
		{
			var root = ParseZCodeJson(text);
			if (root == null)
				return port == null ? text : null;
			if (!PruneZCodeHooks(root) && port == null)
				return text;
			if (HasJsonComments(text) || port is <= 0 or > 65535)
				return null;
			if (port is int number && !AddZCodeHooksToRoot(root, number))
				return null;
			string updated = SerializeJson(root, text);
			return JsonNode.DeepEquals(root, ParseZCodeJson(updated)) ? updated : null;
		}
		catch (Exception error) when (IsJsonInputError(error))
		{
			return port == null ? text : null;
		}
	}

	private static string BuildDeepSeekBlock(string pluginUrl, int port, string newline)
	{
		string quotedPath = "'" + pluginUrl.Replace("'", "''", StringComparison.Ordinal) + "'";
		string quotedUrl = "'" + BuildAgentUrl(port, AgentKind.DeepSeekHarness).Replace("'", "''", StringComparison.Ordinal) + "'";
		return DeepSeekBeginMarker + newline
			+ "- insert:" + newline
			+ "    - id: glimbar-agent" + newline
			+ "      name: " + quotedPath + newline
			+ "      config:" + newline
			+ "        url: " + quotedUrl + newline
			+ DeepSeekEndMarker + newline;
	}

	private static string? RemoveDeepSeekBlock(string text)
	{
		List<(int Start, int EndExclusive)>? begins = FindMarkerLines(text, DeepSeekBeginMarker);
		List<(int Start, int EndExclusive)>? ends = FindMarkerLines(text, DeepSeekEndMarker);
		if (begins == null || ends == null)
			return null;
		if (begins.Count == 0 && ends.Count == 0)
			return text;
		if (!TryLocateDeepSeekBlock(text, out int begin, out int end, out _))
			return null;
		return text.Remove(begin, end - begin);
	}

	private static bool TryLocateDeepSeekBlock(string text, out int begin, out int end, out string block)
	{
		begin = 0;
		end = 0;
		block = "";
		List<(int Start, int EndExclusive)>? begins = FindMarkerLines(text, DeepSeekBeginMarker);
		List<(int Start, int EndExclusive)>? ends = FindMarkerLines(text, DeepSeekEndMarker);
		if (begins == null || ends == null || begins.Count != 1 || ends.Count != 1 || begins[0].Start >= ends[0].Start)
			return false;
		begin = begins[0].Start;
		end = ends[0].EndExclusive;
		block = text[begin..end];
		string normalized = block.Replace("\r\n", "\n", StringComparison.Ordinal);
		return normalized.StartsWith(DeepSeekBeginMarker + "\n", StringComparison.Ordinal)
			&& normalized.TrimEnd().EndsWith(DeepSeekEndMarker, StringComparison.Ordinal)
			&& normalized.Contains("\n- insert:\n", StringComparison.Ordinal)
			&& normalized.Contains("\n    - id: glimbar-agent\n", StringComparison.Ordinal)
			&& normalized.Contains("\n      name: '", StringComparison.Ordinal)
			&& normalized.Contains("\n      config:\n", StringComparison.Ordinal)
			&& normalized.Contains("\n        url: 'http://127.0.0.1:", StringComparison.Ordinal);
	}

	private static string? AddTomlHooks(string text, int port, AgentKind agent, string beginMarker, string endMarker, bool allowV2)
	{
		if (port is <= 0 or > 65535)
			return null;
		string? existing = RemoveTomlHooks(text, agent, beginMarker, endMarker, allowV2);
		if (existing == null)
			return null;
		KikiHookShape shape = DetectKikiHookShape(existing);
		if (shape == KikiHookShape.Unsupported || (!allowV2 && shape == KikiHookShape.V2))
			return null;
		string newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		string block = BuildTomlHooksBlock(agent, port, allowV2 && shape == KikiHookShape.V2, newline, beginMarker, endMarker);
		if (existing.Length == 0)
			return block;
		return existing.EndsWith('\n') ? existing + block : existing + newline + block;
	}

	private static string? RemoveTomlHooks(string text, AgentKind agent, string beginMarker, string endMarker, bool allowV2)
	{
		List<(int Start, int EndExclusive)>? begins = FindMarkerLines(text, beginMarker);
		List<(int Start, int EndExclusive)>? ends = FindMarkerLines(text, endMarker);
		if (begins == null || ends == null)
			return null;
		if (begins.Count == 0 && ends.Count == 0)
			return text;
		if (!TryLocateTomlHooksBlock(text, agent, beginMarker, endMarker, allowV2, out int begin, out int end, out _))
			return null;
		return text.Remove(begin, end - begin);
	}

	private static string BuildTomlHooksBlock(AgentKind agent, int port, bool v2Legacy, string newline, string beginMarker, string endMarker)
	{
		string header = v2Legacy ? "[[hooks.legacy]]" : "[[hooks]]";
		string command = EscapeTomlBasicString(BuildSilentAgentCommand(port, agent));
		var builder = new StringBuilder();
		builder.Append(beginMarker).Append(newline);
		for (int index = 0; index < KikiHookEvents.Length; index++)
		{
			builder.Append(header).Append(newline);
			builder.Append("event = \"").Append(KikiHookEvents[index]).Append("\"").Append(newline);
			builder.Append("command = \"").Append(command).Append("\"").Append(newline);
			builder.Append("timeout = 3").Append(newline);
			if (index + 1 < KikiHookEvents.Length)
				builder.Append(newline);
		}
		builder.Append(endMarker).Append(newline);
		return builder.ToString();
	}

	private static bool TryLocateTomlHooksBlock(string text, AgentKind agent, string beginMarker, string endMarker, bool allowV2, out int begin, out int end, out string block)
	{
		begin = 0;
		end = 0;
		block = "";
		List<(int Start, int EndExclusive)>? begins = FindMarkerLines(text, beginMarker);
		List<(int Start, int EndExclusive)>? ends = FindMarkerLines(text, endMarker);
		if (begins == null || ends == null || begins.Count != 1 || ends.Count != 1 || begins[0].Start >= ends[0].Start)
			return false;
		begin = begins[0].Start;
		end = ends[0].EndExclusive;
		block = text[begin..end];
		string normalized = block.Replace("\r\n", "\n", StringComparison.Ordinal);
		string[] lines = normalized.TrimEnd('\n').Split('\n');
		if (lines.Length < 3 || lines[0].Trim() != beginMarker || lines[^1].Trim() != endMarker)
			return false;
		if (!TryReadPort(normalized, out int port))
			return false;
		string commandLine = "command = \"" + EscapeTomlBasicString(BuildSilentAgentCommand(port, agent)) + "\"";
		const string eventPrefix = "event = \"";
		string? header = null;
		int state = 0;
		bool sawHook = false;
		var seenEvents = new List<string>(KikiHookEvents.Length);
		for (int index = 1; index < lines.Length - 1; index++)
		{
			string line = lines[index].Trim();
			if (line.Length == 0)
				continue;
			if (line is "[[hooks]]" or "[[hooks.legacy]]")
			{
				if (!allowV2 && line == "[[hooks.legacy]]")
					return false;
				if (state is not (0 or 4))
					return false;
				if (header != null && header != line)
					return false;
				header = line;
				state = 1;
				sawHook = true;
				continue;
			}
			if (state == 1 && line.StartsWith(eventPrefix, StringComparison.Ordinal) && line.EndsWith('"'))
			{
				if (line.Length <= eventPrefix.Length + 1)
					return false;
				string eventName = line[eventPrefix.Length..^1];
				if (Array.IndexOf(KikiHookEvents, eventName) < 0 || seenEvents.Contains(eventName))
					return false;
				seenEvents.Add(eventName);
				state = 2;
				continue;
			}
			if (state == 2 && line == commandLine)
			{
				state = 3;
				continue;
			}
			if (state == 3 && line == "timeout = 3")
			{
				state = 4;
				continue;
			}
			return false;
		}
		return sawHook && state == 4 && seenEvents.Count == KikiHookEvents.Length;
	}

	private static KikiHookShape DetectKikiHookShape(string text)
	{
		KikiHookShape shape = KikiHookShape.None;
		bool inRoot = true;
		string? multiline = null;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r').TrimStart('\uFEFF');
			string visible = StripTomlStructure(line, ref multiline).Trim();
			if (visible.Length == 0)
				continue;
			if (visible.StartsWith("[", StringComparison.Ordinal))
			{
				bool isArray = visible.StartsWith("[[", StringComparison.Ordinal) && visible.EndsWith("]]", StringComparison.Ordinal);
				bool isTable = !isArray && visible.EndsWith("]", StringComparison.Ordinal);
				if (!isArray && !isTable)
					continue;
				string name = isArray ? visible[2..^2].Trim() : visible[1..^1].Trim();
				inRoot = false;
				if (name == "hooks")
				{
					KikiHookShape next = isArray ? KikiHookShape.Legacy : KikiHookShape.V2;
					if (!TryMergeKikiHookShape(ref shape, next))
						return KikiHookShape.Unsupported;
				}
				else if (name.StartsWith("hooks.", StringComparison.Ordinal))
				{
					if (shape == KikiHookShape.Legacy && !isArray)
						continue;
					if (!TryMergeKikiHookShape(ref shape, KikiHookShape.V2))
						return KikiHookShape.Unsupported;
				}
				continue;
			}
			if (inRoot && IsRootHooksAssignment(visible))
				return KikiHookShape.Unsupported;
		}
		return shape;
	}

	private static bool TryMergeKikiHookShape(ref KikiHookShape shape, KikiHookShape next)
	{
		if (shape == KikiHookShape.None)
		{
			shape = next;
			return true;
		}
		return shape == next;
	}

	private static bool IsRootHooksAssignment(string visible)
	{
		string trimmed = visible.Trim();
		int equals = trimmed.IndexOf('=');
		if (equals <= 0)
			return false;
		string key = trimmed[..equals].Trim();
		return key == "hooks" || key.StartsWith("hooks.", StringComparison.Ordinal);
	}

	private static string StripTomlStructure(string line, ref string? multiline)
	{
		var visible = new StringBuilder(line.Length);
		int index = 0;
		while (index < line.Length)
		{
			if (multiline != null)
			{
				int close = FindTomlTripleClose(line, multiline, index);
				if (close < 0)
					break;
				index = close + 3;
				multiline = null;
				continue;
			}
			char current = line[index];
			if (current == '#')
				break;
			if (current is '"' or '\'')
			{
				if (index + 2 < line.Length && line[index + 1] == current && line[index + 2] == current)
				{
					string delimiter = current == '"' ? "\"\"\"" : "'''";
					int close = FindTomlTripleClose(line, delimiter, index + 3);
					if (close < 0)
					{
						multiline = delimiter;
						break;
					}
					index = close + 3;
					continue;
				}
				char quote = current;
				index++;
				while (index < line.Length)
				{
					char next = line[index++];
					if (quote == '"' && next == '\\' && index < line.Length)
					{
						index++;
						continue;
					}
					if (next == quote)
						break;
				}
				continue;
			}
			visible.Append(current);
			index++;
		}
		return visible.ToString();
	}

	private static int FindTomlTripleClose(string line, string delimiter, int start)
	{
		int index = line.IndexOf(delimiter, start, StringComparison.Ordinal);
		while (index >= 0)
		{
			if (delimiter[0] == '"')
			{
				int slashes = 0;
				for (int before = index - 1; before >= 0 && line[before] == '\\'; before--)
					slashes++;
				if ((slashes & 1) == 1)
				{
					index = line.IndexOf(delimiter, index + 1, StringComparison.Ordinal);
					continue;
				}
			}
			return index;
		}
		return -1;
	}

	private static string EscapeTomlBasicString(string value)
	{
		return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
	}

	private static List<(int Start, int EndExclusive)>? FindMarkerLines(string text, string marker)
	{
		var lines = new List<(int Start, int EndExclusive)>();
		int search = 0;
		while (true)
		{
			int index = text.IndexOf(marker, search, StringComparison.Ordinal);
			if (index < 0)
				return lines;
			search = index + marker.Length;
			bool lineStart = index == 0 || text[index - 1] == '\n' || (index == 1 && text[0] == '\uFEFF');
			int lineEnd = text.IndexOf('\n', index);
			int contentEnd = lineEnd < 0 ? text.Length : lineEnd;
			if (contentEnd > index && text[contentEnd - 1] == '\r')
				contentEnd--;
			if (!lineStart || text[index..contentEnd].TrimEnd() != marker)
				return null;
			lines.Add((index, lineEnd < 0 ? text.Length : lineEnd + 1));
		}
	}

	private static bool IsEmptyOrYamlSequence(string text)
	{
		bool sawItem = false;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r').TrimStart('\uFEFF');
			if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
				continue;
			if (line[0] == '\t' || (line[0] == ' ' && !sawItem))
				return false;
			if (line[0] == ' ')
				continue;
			if (line[0] != '-')
				return false;
			if (line.Length > 1 && (line[1] == '\t' || (!char.IsWhiteSpace(line[1]) && line[1] != '#')))
				return false;
			sawItem = true;
		}
		return true;
	}

	private static bool TryFindEmptyYamlSequence(string text, out int tokenIndex)
	{
		tokenIndex = -1;
		int offset = 0;
		foreach (string rawLine in text.Split('\n'))
		{
			string line = rawLine.TrimEnd('\r');
			int lineStart = offset == 0 && line.StartsWith('\uFEFF') ? offset + 1 : offset;
			string trimmed = line.TrimStart('\uFEFF').Trim();
			if (trimmed.Length == 0 || trimmed.StartsWith('#'))
			{
				offset += rawLine.Length + 1;
				continue;
			}
			if (trimmed != "[]" || tokenIndex >= 0)
				return false;
			tokenIndex = line.IndexOf("[]", StringComparison.Ordinal) + lineStart;
			offset += rawLine.Length + 1;
		}
		return tokenIndex >= 0;
	}
}
