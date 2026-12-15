using System;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Clipboard;

public static class ExtensionWorkerPatcher
{
	public const string ShimFileName = "glimbar-shim.js";

	public const string BackgroundFileName = "glimbar-background.js";

	public const string ShimSource = """
		// Glimbar: chrome.windows and chrome.tabs as an extension expects them in Chrome.
		(() => {
		  try {
		    const api = globalThis.chrome;
		    if (!api || !api.tabs || (api.tabs.create && api.tabs.create.glimbar)) return;

		    // Called with a callback underneath, which Manifest V2 and V3 both take; the caller
		    // gets a promise or its own callback, as it asked. fix adjusts the arguments, map the answer.
		    const wrap = (target, name, fix, map) => {
		      const original = target && target[name];
		      if (typeof original !== 'function') return;
		      const shim = (...args) => {
		        const callback = typeof args[args.length - 1] === 'function' ? args.pop() : null;
		        const fixed = fix(args);
		        if (callback) { original.apply(target, [...fixed, result => callback(map(result))]); return undefined; }
		        return new Promise((resolve, reject) => original.apply(target, [...fixed, result => {
		          const error = api.runtime && api.runtime.lastError;
		          if (error) reject(new Error(error.message)); else resolve(map(result));
		        }]));
		      };
		      shim.glimbar = true;
		      target[name] = shim;
		    };

		    // WebView2's windows are "popup" windows; to an extension they are the browser's normal ones.
		    const normal = w => (w && w.type === 'popup' ? { ...w, type: 'normal' } : w);
		    const widen = f => (f && Array.isArray(f.windowTypes) && f.windowTypes.includes('normal') && !f.windowTypes.includes('popup')
		      ? { ...f, windowTypes: [...f.windowTypes, 'popup'] } : f);
		    const first = args => (args.length ? [widen(args[0]), ...args.slice(1)] : args);
		    wrap(api.windows, 'getAll', first, ws => (Array.isArray(ws) ? ws.map(normal) : ws));
		    wrap(api.windows, 'getCurrent', first, normal);
		    wrap(api.windows, 'getLastFocused', first, normal);
		    wrap(api.windows, 'get', args => (args.length > 1 ? [args[0], widen(args[1]), ...args.slice(2)] : args), normal);
		    wrap(api.tabs, 'query', args => {
		      const q = args[0];
		      if (!q || q.windowType !== 'normal') return args;
		      const { windowType, ...rest } = q;
		      return [rest, ...args.slice(1)];
		    }, tabs => tabs);

		    // WebView2 can omit the created tab. Keep only one unconfirmed create in flight.
		    const tabs = api.tabs;
		    const create = tabs.create;
		    if (typeof create !== 'function' || !tabs.onCreated) return;
		    const hasId = tab => tab && Number.isInteger(tab.id) && tab.id >= 0;
		    const matches = (request, tab) => {
		      if (!hasId(tab) || !request?.url) return false;
		      if (request.windowId != null && request.windowId !== tab.windowId) return false;
		      if (request.openerTabId != null && request.openerTabId !== tab.openerTabId) return false;
		      const url = tab.pendingUrl || tab.url;
		      if (!url) return false;
		      if (url === request.url) return true;
		      try { return new URL(url).href === new URL(request.url).href; }
		      catch { return false; }
		    };
		    const requests = [];
		    // A native result can precede its onCreated event, even across same-URL requests.
		    const recentIds = new Set();
		    let pending;
		    tabs.onCreated.addListener(tab => pending?.(tab));
		    const createNext = () => {
		      const { args, resolve, reject } = requests[0];
		      let missing = false, candidate;
		      const finish = (tab, error) => {
		        if (pending !== onCreated) return;
		        pending = undefined;
		        clearTimeout(timer);
		        if (hasId(tab)) {
		          recentIds.add(tab.id);
		          if (recentIds.size > 64) recentIds.delete(recentIds.values().next().value);
		        }
		        if (error) reject(error); else resolve(tab);
		        requests.shift();
		        if (requests.length) Promise.resolve().then(createNext);
		      };
		      const onCreated = tab => {
		        if (!matches(args[0], tab) || recentIds.has(tab.id)) return;
		        if (missing) { finish(tab); return; }
		        // Do not let an early event win over the native ID or choose between two matches.
		        candidate = candidate === undefined || candidate?.id === tab.id ? tab : null;
		      };
		      pending = onCreated;
		      const timer = setTimeout(() => finish(undefined), 5000);
		      try {
		        create.apply(tabs, [...args, tab => {
		          const error = api.runtime && api.runtime.lastError;
		          if (error) finish(undefined, new Error(error.message));
		          else if (hasId(tab)) finish(tab);
		          else if (candidate !== undefined) finish(candidate || undefined);
		          else missing = true;
		        }]);
		      } catch (error) { finish(undefined, error); }
		    };
		    const opened = (...args) => {
		      const callback = typeof args[args.length - 1] === 'function' ? args.pop() : null;
		      // Capture createProperties at invocation, even when a caller reuses the object.
		      if (args[0] && typeof args[0] === 'object') args[0] = { ...args[0] };
		      const answer = new Promise((resolve, reject) => {
		        requests.push({ args, resolve, reject });
		        if (requests.length === 1) createNext();
		      });
		      if (callback) { answer.then(callback, () => callback()); return undefined; }
		      return answer;
		    };
		    opened.glimbar = true;
		    tabs.create = opened;
		  } catch (error) {
		    // A WebView may expose read-only APIs. Leave the extension running.
		    globalThis.console?.debug?.('Glimbar extension compatibility unavailable', error);
		  }
		})();

		""";

	private static readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	public static string? PatchBackgroundManifest(string manifestJson, out string? originalWorkerPath, out string? wrapperPath, out bool isModule)
	{
		originalWorkerPath = null;
		wrapperPath = null;
		isModule = false;
		JsonNode? manifest;
		try
		{
			manifest = JsonNode.Parse(manifestJson, documentOptions: new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
		}
		catch (JsonException)
		{
			return null;
		}
		if (manifest is not JsonObject root || root["background"] is not JsonObject background)
			return null;

		if (background["service_worker"] is JsonValue worker && worker.TryGetValue<string>(out string? path) && path.Length > 0)
		{
			path = path.TrimStart('/');
			if (path == BackgroundFileName || path.EndsWith("/" + BackgroundFileName, StringComparison.Ordinal))
				return null;
			originalWorkerPath = path;
			wrapperPath = path[..(path.LastIndexOf('/') + 1)] + BackgroundFileName;
			isModule = background["type"] is JsonValue type && type.TryGetValue<string>(out string? kind) && kind == "module";
			background["service_worker"] = wrapperPath;
		}
		else if (background["scripts"] is JsonArray scripts)
		{
			if (scripts.Any(node => node is JsonValue script && script.TryGetValue<string>(out string? file) && file.TrimStart('/') == ShimFileName))
				return null;
			scripts.Insert(0, ShimFileName);
		}
		else
			return null;
		return root.ToJsonString(_jsonOptions);
	}

	public static string BuildWorkerWrapper(string originalWorkerPath, bool isModule) => isModule
		? $"import \"/{ShimFileName}\";\nimport \"/{originalWorkerPath}\";\n"
		: $"try {{ importScripts(\"/{ShimFileName}\"); }} catch (error) {{ }}\nimportScripts(\"/{originalWorkerPath}\");\n";

	public static string? InjectShimIntoHtml(string html)
	{
		if (html.Contains(ShimFileName, StringComparison.OrdinalIgnoreCase))
			return null;
		const string script = "<script src=\"/" + ShimFileName + "\"></script>";
		Regex[] openingTags = [HtmlHeadTagRegex.GetRegex(), HtmlOpenTagRegex.GetRegex(), DoctypeRegex.GetRegex()];
		foreach (Regex tag in openingTags)
		{
			Match match = tag.Match(html);
			if (match.Success)
				return html.Insert(match.Index + match.Length, script);
		}
		return script + html;
	}
}
