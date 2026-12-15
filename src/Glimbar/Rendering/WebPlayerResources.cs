namespace Glimbar.Rendering;

internal static class WebPlayerResources
{
    internal const string VideoPage = """
        <!doctype html><html><head><meta charset="utf-8"><title>Video</title>
        <style>html,body{margin:0;height:100%;background:#000;overflow:hidden}iframe{width:100%;height:100%;border:0;display:block}</style></head>
        <body><script>
        var q=new URLSearchParams(location.search),v=q.get('v')||'',t=q.get('t')||'0';
        document.write('<iframe src="https://www.youtube.com/embed/'+encodeURIComponent(v)+'?autoplay=1&start='+encodeURIComponent(t)+'&rel=0&modestbranding=1" referrerpolicy="origin" allow="autoplay; encrypted-media; picture-in-picture" allowfullscreen></iframe>');
        </script></body></html>
        """;

    internal const string ExtensionListStyles = """
        ;font:13px/1.3 Geist,"Segoe UI",sans-serif;user-select:none;overflow:hidden}
        .head{display:flex;align-items:center;justify-content:space-between;padding:12px 14px 8px;font-size:10.5px;letter-spacing:.14em;text-transform:uppercase;color:#7d7b76;font-family:ui-monospace,Consolas,monospace}
        .row{display:flex;align-items:center;gap:10px;height:44px;padding:0 10px 0 14px;cursor:pointer}
        .row:hover{background:rgba(239,237,232,.06)}.row.off{opacity:.45}
        .row img,.row .blank{width:20px;height:20px;border-radius:5px;flex:none}.row .blank{background:rgba(239,237,232,.15)}
        .name{flex:1;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;font-weight:500}
        .icon{width:28px;height:28px;border-radius:14px;border:0;background:transparent;color:rgba(239,237,232,.55);display:grid;place-items:center;cursor:pointer;padding:0}
        .icon:hover{background:rgba(239,237,232,.1);color:
        """;

    internal const string ExtensionOptionsIcon =
        "<svg width=15 height=15 viewBox='0 0 24 24' fill=none stroke=currentColor stroke-width=1.75 stroke-linecap=round stroke-linejoin=round><path d='M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z'/><circle cx=12 cy=12 r=3/></svg>";

    internal const string MeasurePopupScript =
        "(()=>{const b=document.body;if(!b)return JSON.stringify([0,0]);let r=0,d=0;for(const e of b.querySelectorAll('*')){const x=e.getBoundingClientRect();if(x.width>0&&x.height>0){r=Math.max(r,x.right);d=Math.max(d,x.bottom);}}const s=getComputedStyle(b);r+=parseFloat(s.marginRight||0)+parseFloat(s.paddingRight||0);d+=parseFloat(s.marginBottom||0)+parseFloat(s.paddingBottom||0);return JSON.stringify([Math.ceil(r),Math.ceil(d)]);})()";

    internal const string YouTubePlayerScript =
        "(function(){if(!/(^|\\.)youtube(-nocookie)?\\.com$/.test(location.hostname))return;var heavy=/vp0?9|av01/i;if(window.MediaSource){var mt=MediaSource.isTypeSupported.bind(MediaSource);MediaSource.isTypeSupported=function(t){return heavy.test(t)?false:mt(t);};}var cp=HTMLMediaElement.prototype.canPlayType;HTMLMediaElement.prototype.canPlayType=function(t){return heavy.test(t)?'':cp.call(this,t);};if(navigator.mediaCapabilities){var dc=navigator.mediaCapabilities.decodingInfo.bind(navigator.mediaCapabilities);navigator.mediaCapabilities.decodingInfo=function(c){var t=c&&c.video&&c.video.contentType||'';return heavy.test(t)?Promise.resolve({supported:false,smooth:false,powerEfficient:false}):dc(c);};}})();";

    internal const string ExtensionShimScript = """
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

            // chrome.tabs.create answers with the tab it opened, which WebView2 leaves out: the
            // tab WebView2 reports as created next is the one.
            const tabs = api.tabs;
            const create = tabs.create;
            if (typeof create !== 'function' || !tabs.onCreated) return;
            const waiting = [];
            const unwait = finish => { const i = waiting.indexOf(finish); if (i >= 0) waiting.splice(i, 1); };
            tabs.onCreated.addListener(tab => { const next = waiting.shift(); if (next) next(tab); });
            const opened = (...args) => {
              const callback = typeof args[args.length - 1] === 'function' ? args.pop() : null;
              const answer = new Promise((resolve, reject) => {
                let done = false;
                const finish = tab => { if (!done) { done = true; unwait(finish); resolve(tab); } };
                waiting.push(finish);
                setTimeout(() => finish(undefined), 5000);
                create.apply(tabs, [...args, tab => {
                  const error = api.runtime && api.runtime.lastError;
                  if (error) { if (!done) { done = true; unwait(finish); reject(new Error(error.message)); } }
                  else if (tab && typeof tab.id === 'number') finish(tab);
                }]);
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
}
