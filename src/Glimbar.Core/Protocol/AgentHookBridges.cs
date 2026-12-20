using System;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Protocol;

internal static class AgentHookBridges
{
	private const string JsHttpTransport = """
		import http from "node:http";
		import https from "node:https";
		function postToGlimbar(endpoint, body) {
			return new Promise((resolve) => {
				let timer;
				let settled = false;
				const finish = () => {
					if (settled) return;
					settled = true;
					if (timer !== undefined) clearTimeout(timer);
					resolve();
				};
				try {
					const target = new URL(endpoint);
					const transport = target.protocol === "https:" ? https : http;
					const request = transport.request({
						protocol: target.protocol,
						hostname: target.hostname,
						port: target.port || (target.protocol === "https:" ? 443 : 80),
						path: target.pathname + target.search,
						method: "POST",
						headers: {
							"content-type": "application/json",
							"content-length": Buffer.byteLength(body),
						},
					}, (response) => {
						response.on("end", finish);
						response.on("error", finish);
						response.resume();
					});
					timer = setTimeout(() => {
						request.destroy();
						finish();
					}, 1500);
					if (typeof timer.unref === "function") timer.unref();
					request.on("error", finish);
					request.on("close", finish);
					request.end(body);
				} catch {
					finish();
				}
			});
		}
		""";

	internal static string BuildOhMyPiBridge(int port)
	{
		const string template = """
		/* glimbar-agent:omp:managed */
		__TRANSPORT__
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
				return postToGlimbar(endpoint, body);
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
		return template.Replace("__ENDPOINT__", AgentHookCommands.BuildAgentUrl(port, AgentKind.OhMyPi), StringComparison.Ordinal)
			.Replace("__TRANSPORT__", JsHttpTransport, StringComparison.Ordinal);
	}

	internal static string BuildPiBridge(int port)
	{
		const string template = """
		/* glimbar-agent:pi:managed */
		__TRANSPORT__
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
				return postToGlimbar(endpoint, body);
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
		return template.Replace("__ENDPOINT__", AgentHookCommands.BuildAgentUrl(port, AgentKind.Pi), StringComparison.Ordinal)
			.Replace("__TRANSPORT__", JsHttpTransport, StringComparison.Ordinal);
	}

	internal static string BuildDeepSeekBridge(int port)
	{
		const string template = """
		/* glimbar-agent:deepseek:managed */
		__TRANSPORT__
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
					void postToGlimbar(endpoint, body);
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
		return template.Replace("__ENDPOINT__", AgentHookCommands.BuildAgentUrl(port, AgentKind.DeepSeekHarness), StringComparison.Ordinal)
			.Replace("__TRANSPORT__", JsHttpTransport, StringComparison.Ordinal);
	}

	internal static string BuildOpenCodeBridge(int port)
	{
		const string template = """
		/* glimbar-agent:opencode:managed */
		__TRANSPORT__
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
						void postToGlimbar(endpoint, body);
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
		return template.Replace("__ENDPOINT__", AgentHookCommands.BuildAgentUrl(port, AgentKind.OpenCode), StringComparison.Ordinal)
			.Replace("__TRANSPORT__", JsHttpTransport, StringComparison.Ordinal);
	}

	internal static bool IsManagedBridge(string text, AgentKind agent)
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
			&& text.Contains("/agent?source=" + AgentHookCommands.GetAgentKey(agent), StringComparison.Ordinal);
	}
}
