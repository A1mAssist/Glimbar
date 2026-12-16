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
        ;font:13px/1.3 Sora,"Segoe UI",sans-serif;user-select:none;overflow:hidden}
        .head{display:flex;align-items:center;justify-content:space-between;padding:12px 14px 8px;font-size:10.5px;letter-spacing:.14em;text-transform:uppercase;color:#7d7b76;font-family:"IBM Plex Mono",ui-monospace,Consolas,monospace}
        .row{display:flex;align-items:center;gap:10px;height:44px;padding:0 10px 0 14px;cursor:pointer}
        .row:hover{background:rgba(239,237,232,.06)}.row.off{opacity:.45}
        .row img,.row .blank{width:20px;height:20px;border-radius:5px;flex:none}.row .blank{background:rgba(239,237,232,.15)}
        .name{flex:1;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;font-weight:500}
        .icon{width:28px;height:28px;border-radius:14px;border:0;background:transparent;color:rgba(239,237,232,.55);display:grid;place-items:center;cursor:pointer;padding:0}
        .icon:hover{background:rgba(239,237,232,.1);color:
        """;

    internal const string ExtensionOptionsIcon =
        "<svg width=15 height=15 viewBox='0 0 24 24' fill='currentColor'><path d='M2 11.9998C2 11.1353 2.1097 10.2964 2.31595 9.49631C3.40622 9.55283 4.48848 9.01015 5.0718 7.99982C5.65467 6.99025 5.58406 5.78271 4.99121 4.86701C6.18354 3.69529 7.66832 2.82022 9.32603 2.36133C9.8222 3.33385 10.8333 3.99982 12 3.99982C13.1667 3.99982 14.1778 3.33385 14.674 2.36133C16.3317 2.82022 17.8165 3.69529 19.0088 4.86701C18.4159 5.78271 18.3453 6.99025 18.9282 7.99982C19.5115 9.01015 20.5938 9.55283 21.6841 9.49631C21.8903 10.2964 22 11.1353 22 11.9998C22 12.8643 21.8903 13.7032 21.6841 14.5033C20.5938 14.4468 19.5115 14.9895 18.9282 15.9998C18.3453 17.0094 18.4159 18.2169 19.0088 19.1326C17.8165 20.3043 16.3317 21.1794 14.674 21.6383C14.1778 20.6658 13.1667 19.9998 12 19.9998C10.8333 19.9998 9.8222 20.6658 9.32603 21.6383C7.66832 21.1794 6.18354 20.3043 4.99121 19.1326C5.58406 18.2169 5.65467 17.0094 5.0718 15.9998C4.48848 14.9895 3.40622 14.4468 2.31595 14.5033C2.1097 13.7032 2 12.8643 2 11.9998ZM6.80385 14.9998C7.43395 16.0912 7.61458 17.3459 7.36818 18.5236C7.77597 18.8138 8.21005 19.0652 8.66489 19.2741C9.56176 18.4712 10.7392 17.9998 12 17.9998C13.2608 17.9998 14.4382 18.4712 15.3351 19.2741C15.7899 19.0652 16.224 18.8138 16.6318 18.5236C16.3854 17.3459 16.566 16.0912 17.1962 14.9998C17.8262 13.9085 18.8225 13.1248 19.9655 12.7493C19.9884 12.5015 20 12.2516 20 11.9998C20 11.7481 19.9884 11.4981 19.9655 11.2504C18.8225 10.8749 17.8262 10.0912 17.1962 8.99982C16.566 7.90845 16.3854 6.65378 16.6318 5.47605C16.224 5.18588 15.7899 4.93447 15.3351 4.72552C14.4382 5.52844 13.2608 5.99982 12 5.99982C10.7392 5.99982 9.56176 5.52844 8.66489 4.72552C8.21005 4.93447 7.77597 5.18588 7.36818 5.47605C7.61458 6.65378 7.43395 7.90845 6.80385 8.99982C6.17376 10.0912 5.17754 10.8749 4.03451 11.2504C4.01157 11.4981 4 11.7481 4 11.9998C4 12.2516 4.01157 12.5015 4.03451 12.7493C5.17754 13.1248 6.17376 13.9085 6.80385 14.9998ZM12 14.9998C10.3431 14.9998 9 13.6567 9 11.9998C9 10.343 10.3431 8.99982 12 8.99982C13.6569 8.99982 15 10.343 15 11.9998C15 13.6567 13.6569 14.9998 12 14.9998ZM12 12.9998C12.5523 12.9998 13 12.5521 13 11.9998C13 11.4475 12.5523 10.9998 12 10.9998C11.4477 10.9998 11 11.4475 11 11.9998C11 12.5521 11.4477 12.9998 12 12.9998Z'/></svg>";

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
