namespace Glimbar.Core.UiSupport;

internal static class PhonePageResources
{
    internal const string Styles = """
        :root{--ink:#0c0c0e;--ink-2:#131316;--line:#26262c;--paper:#efede8;--paper-2:#b9b6ae;--muted:#7d7b76;--ok:#30d158;
        --body:"Sora","Microsoft YaHei UI","Microsoft YaHei","Segoe UI Variable Text",-apple-system,system-ui,sans-serif;--mono:"IBM Plex Mono",ui-monospace,"SF Mono",Menlo,Consolas,monospace}
        *{box-sizing:border-box}html{-webkit-text-size-adjust:100%;background:var(--ink)}
        body{margin:0;background:var(--ink);color:var(--paper);font:16px/1.55 var(--body);-webkit-font-smoothing:antialiased}
        main{max-width:520px;margin:0 auto;padding:max(14px,env(safe-area-inset-top)) 22px max(36px,env(safe-area-inset-bottom))}
        svg{width:18px;height:18px;flex:none}
        .island{margin:0 auto 36px;width:max-content;max-width:100%;display:flex;align-items:center;gap:10px;height:36px;padding:0 18px 0 14px;border-radius:999px;background:#000;box-shadow:0 0 0 1px #ffffff12,0 20px 40px -20px #000}
        .island b{font:500 12px/1 var(--mono);letter-spacing:.1em;text-transform:uppercase;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .dot{width:7px;height:7px;border-radius:50%;background:var(--ok);flex:none;animation:beat 2.6s ease-in-out infinite}
        @keyframes beat{0%,100%{box-shadow:0 0 0 0 #30d15866}50%{box-shadow:0 0 0 5px #30d15800}}
        .kicker{margin:0 0 12px;font:12px/1 var(--mono);letter-spacing:.22em;text-transform:uppercase;color:var(--muted)}
        h1{margin:0 0 30px;font-size:clamp(34px,10.5vw,46px);line-height:1.02;letter-spacing:-.045em;font-weight:700;overflow-wrap:anywhere}
        h1 span{color:var(--paper-2)}
        .note{display:flex;align-items:center;gap:10px;margin:-14px 0 26px;font:12px/1.4 var(--mono);letter-spacing:.14em;text-transform:uppercase;color:var(--ok)}
        section{border-top:1px solid var(--line);padding:18px 0 24px}
        .label{display:flex;align-items:baseline;gap:14px;margin:0 0 4px;font:11.5px/1 var(--mono);letter-spacing:.2em;text-transform:uppercase;color:var(--muted)}
        .label b{font-weight:500;color:var(--paper)}.label .end{margin-left:auto}.label a{color:var(--paper-2);text-decoration:none}
        .hint,.empty{margin:10px 0 0;font:12.5px/1.6 var(--mono);color:var(--muted)}.empty{margin-bottom:4px}
        .row{display:grid;grid-template-columns:minmax(0,1fr) auto;column-gap:16px;align-items:center;padding:15px 0;border-bottom:1px solid var(--line);color:inherit;text-decoration:none;-webkit-tap-highlight-color:transparent}
        .row:last-child{border-bottom:0;padding-bottom:4px}
        .name{font-size:17px;font-weight:600;letter-spacing:-.015em;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .meta{grid-column:1;margin-top:3px;font:11.5px/1 var(--mono);letter-spacing:.12em;text-transform:uppercase;color:var(--muted)}
        .go{grid-column:2;grid-row:1/span 2;width:42px;height:42px;border-radius:50%;display:grid;place-items:center;box-shadow:inset 0 0 0 1px var(--line);transition:background .2s,color .2s}
        .row:active .go{background:var(--paper);color:var(--ink)}.row.dim .name{color:var(--muted)}
        .btn{display:flex;align-items:center;justify-content:center;gap:10px;width:100%;height:52px;margin:16px 0 0;border:0;border-radius:999px;font:600 16px/1 var(--body);letter-spacing:-.01em;cursor:pointer;-webkit-appearance:none;appearance:none;transition:transform .2s,opacity .2s}
        .btn:active{transform:scale(.985)}.btn:disabled{opacity:.5}
        .paper{background:var(--paper);color:var(--ink)}.accent{background:var(--accent);color:var(--on-accent);margin-top:10px}
        .paper input{position:absolute;width:1px;height:1px;opacity:0}
        .js #up .accent{display:none}.js #up.ready .accent{display:flex}
        .bar{height:2px;margin:14px 0 0;background:var(--line);border-radius:2px;overflow:hidden}.bar i{display:block;height:100%;width:0;background:var(--accent);transition:width .2s}
        .clip{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:16px;align-items:start;padding:15px 0;border-bottom:1px solid var(--line)}
        .clip:last-child{border-bottom:0;padding-bottom:4px}
        .clip p{margin:0;font-size:15px;line-height:1.5;white-space:pre-wrap;overflow-wrap:anywhere;display:-webkit-box;-webkit-line-clamp:4;-webkit-box-orient:vertical;overflow:hidden}
        .copy{height:32px;padding:0 14px;border:0;border-radius:999px;background:transparent;box-shadow:inset 0 0 0 1px var(--line);color:var(--paper);font:500 11px/1 var(--mono);letter-spacing:.16em;text-transform:uppercase;cursor:pointer}
        .copy.done{color:var(--ok);box-shadow:inset 0 0 0 1px #30d15855}
        .src{position:absolute;left:-9999px;width:1px;height:1px;opacity:0}
        textarea{display:block;width:100%;margin:14px 0 0;min-height:104px;padding:14px 16px;border:0;border-radius:20px;background:var(--ink-2);box-shadow:inset 0 0 0 1px var(--line);color:var(--paper);font:16px/1.5 var(--body);resize:vertical;outline:0}
        textarea:focus{box-shadow:inset 0 0 0 1px var(--accent)}textarea::placeholder{color:var(--muted)}
        footer{border-top:1px solid var(--line);padding-top:18px;font:11.5px/1.7 var(--mono);color:var(--muted)}
        """;

    internal const string Script = """
        (function(){
        document.documentElement.className+=' js';
        var form=document.getElementById('up');
        if(form){var input=form.querySelector('input[type=file]'),picked=document.getElementById('picked'),bar=form.querySelector('.bar'),fill=bar.querySelector('i'),btn=form.querySelector('button'),first=picked.textContent;
        input.addEventListener('change',function(){var n=input.files.length;picked.textContent=n===0?first:n===1?input.files[0].name+' picked':n+' files picked';form.classList.toggle('ready',n>0);});
        form.addEventListener('submit',function(e){if(!window.XMLHttpRequest||!window.FormData||input.files.length===0)return;e.preventDefault();
        var x=new XMLHttpRequest();x.open('POST',form.getAttribute('action'));bar.hidden=false;btn.disabled=true;btn.textContent='Sending';
        var t0=Date.now(),last=t0,lastBytes=0,rate=0;
        function mb(b){return b>=1073741824?(b/1073741824).toFixed(2)+' GB':b>=1048576?(b/1048576).toFixed(1)+' MB':Math.max(1,Math.round(b/1024))+' KB';}
        function left(s){s=Math.ceil(s);return s<60?s+' s left':s<3600?Math.floor(s/60)+' min '+(s%60)+' s left':Math.floor(s/3600)+' h '+Math.floor(s%3600/60)+' min left';}
        x.upload.onprogress=function(ev){if(!ev.lengthComputable)return;var now=Date.now(),share=ev.loaded/ev.total;fill.style.width=(share*100)+'%';
        if(ev.loaded>=ev.total){btn.textContent='Saving on the PC';picked.textContent=mb(ev.total)+' sent in '+left((now-t0)/1000).replace(' left','')+'. Saving on the PC';return;}
        if(now-last<400)return;var r=(ev.loaded-lastBytes)/((now-last)/1000);rate=rate?rate*0.7+r*0.3:r;last=now;lastBytes=ev.loaded;
        btn.textContent='Sending '+Math.floor(share*100)+'%';
        picked.textContent=mb(ev.loaded)+' of '+mb(ev.total)+' · '+mb(rate)+'/s'+(rate>0?' · '+left((ev.total-ev.loaded)/rate):'');};
        x.onload=function(){document.open();document.write(x.responseText);document.close();};
        x.onerror=function(){btn.disabled=false;btn.textContent='Send to the PC';bar.hidden=true;picked.textContent='Could not send. Is the code still open on the PC?';};
        x.send(new FormData(form));});}
        document.addEventListener('click',function(e){var b=e.target.closest?e.target.closest('.copy'):null;if(!b)return;
        var src=b.parentNode.querySelector('.src'),text=src.value,ok=false;
        function done(){b.classList.add('done');b.textContent='Copied';setTimeout(function(){b.classList.remove('done');b.textContent='Copy';},1600);}
        function select(){src.focus();src.select();src.setSelectionRange(0,text.length);
        try{ok=document.execCommand('copy');}catch(e){ok=false;}src.blur();if(ok)done();else b.textContent='Hold the text';}
        if(navigator.clipboard&&window.isSecureContext){navigator.clipboard.writeText(text).then(done,select);return;}
        select();});
        var box=document.getElementById('clips');
        if(box&&window.fetch&&window.JSON){var version=box.getAttribute('data-version'),misses=0,closed=false;
        function renumber(){var n=0;document.querySelectorAll('main>section').forEach(function(s){if(s.hidden)return;var l=s.querySelector('.label>span');if(l){n++;l.textContent=(n<10?'0':'')+n;}});}
        function draw(list){box.querySelectorAll('.clip').forEach(function(c){c.remove();});
        list.forEach(function(text){var c=document.createElement('div'),p=document.createElement('p'),b=document.createElement('button'),src=document.createElement('textarea');
        c.className='clip';p.textContent=text.length>320?text.slice(0,320)+'…':text;b.type='button';b.className='copy';b.textContent='Copy';
        src.className='src';src.setAttribute('aria-hidden','true');src.tabIndex=-1;src.value=text;c.appendChild(p);c.appendChild(b);c.appendChild(src);box.appendChild(c);});
        box.hidden=list.length===0;renumber();}
        function next(){if(!closed)setTimeout(ask,misses>3?6000:2000);}
        function ask(){if(document.hidden){next();return;}
        fetch(version===null?'clips':'clips?since='+encodeURIComponent(version),{cache:'no-store'}).then(function(r){
        if(r.status===404){closed=true;draw([]);return;}
        if(!r.ok)throw new Error('Could not refresh clips');
        var current=r.headers.get('X-Clips-Version');return r.json().then(function(list){
        if(list===null&&current!==null&&current===version)return;
        if(!Array.isArray(list)||!list.every(function(clip){return typeof clip==='string';}))throw new TypeError('Invalid clip list');
        draw(list);version=current;});})
        .then(function(){misses=0;next();})
        .catch(function(){misses++;next();});}
        next();}
        })();
        """;
}
