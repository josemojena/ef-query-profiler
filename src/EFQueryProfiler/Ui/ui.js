var gt={"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"},r=t=>String(t).replace(/[&<>"']/g,e=>gt[e]),$=t=>t===void 0?"\u2013":`${t>=100?Math.round(t):t.toFixed(1)} ms`;function D(t,e){let n=e.endsWith("/")?e:`${e}/`;return t.startsWith(n)?t.slice(n.length):t}function we(t,e){if(e!=="none")return`${e}://file${encodeURI(t.file)}:${t.line}:${t.column??1}`}function H(t){if(/\$\d+/.test(t.sql))return t.sql.replace(/\$(\d+)/g,(n,a)=>{let s=Number(a)-1;return s<t.params.length?ve(t.params[s]):n});let e=0;return t.sql.replace(/('(?:[^']|'')*')|\?/g,(n,a)=>a??(e<t.params.length?ve(t.params[e++]):n))}function ve(t){return t==null?"NULL":typeof t=="number"||typeof t=="boolean"?String(t):`'${(typeof t=="string"?t:JSON.stringify(t)).replaceAll("'","''")}'`}var M=t=>t===void 0?"muted":t>=500?"bad":t>=400?"warn":"ok",bt=new Set(["script","startup","task","background"]),q=t=>!bt.has(t.kind),L=t=>q(t)?`<span class="status tone-${M(t.response?.status)}">${r(t.request.method)} ${t.response?.status??"\u2026"}</span>`:`<span class="status tone-muted">${t.kind}</span>`;var ne=/(\s+)|('(?:[^']|'')*'?)|("(?:[^"]|"")*"?|`(?:[^`]|``)*`?)|(--[^\n]*|\/\*[\s\S]*?(?:\*\/|$))|(\$\d+|\?)|([A-Za-z_][\w$]*)|(\()|(\))|(,)|([^\s'"`(),A-Za-z_$?]+|\$)/g,se=["string","name","comment","param","word","open","close","comma"];function ye(t){let e=[],n=!1;for(let a of t.matchAll(ne)){if(a[1]){n=!0;continue}let s=se.find((o,l)=>a[l+2]!==void 0)??"other",i=a[0];e.push({kind:s,text:i,upper:s==="word"?i.toUpperCase():i,spaced:n}),n=!1}return e}function ke(t){let e=new Map,n=[];return t.forEach((a,s)=>{a.kind==="open"?n.push(s):a.kind==="close"&&n.length&&e.set(n.pop(),s)}),e}var Se=50,xt="  ",$t=/\$[A-Za-z_]*\$/,vt=new Set(["SELECT","RETURNING","SET","GROUP BY","ORDER BY"]),wt=new Set(["WHERE","HAVING"]),Te=new Set(["NATURAL","LEFT","RIGHT","FULL","INNER","CROSS","OUTER"]),yt=new Set(`SELECT FROM WHERE AND OR NOT IN IS NULL AS ON JOIN LEFT RIGHT INNER OUTER FULL CROSS NATURAL
  LATERAL GROUP ORDER BY HAVING LIMIT OFFSET FETCH INSERT INTO VALUES UPDATE SET DELETE RETURNING
  UNION INTERSECT EXCEPT ALL DISTINCT CASE WHEN THEN ELSE END EXISTS BETWEEN LIKE ILIKE ASC DESC
  NULLS FIRST LAST WITH TRUE FALSE CONFLICT DO NOTHING BEGIN COMMIT ROLLBACK SAVEPOINT RELEASE FOR
  SHARE ANY`.split(/\s+/));function P(t){let e=ye(t);if(e.some(h=>h.kind==="comment"&&h.text.startsWith("--"))||$t.test(t))return t.trim();let a=ke(e),s=h=>e[h]?.upper??"",i=h=>xt.repeat(h),o=h=>(a.get(h)??h)+1,l=h=>{let x=s(h),b=s(h-1),f=s(h+1);if(e[h]?.kind!=="word")return 0;switch(x){case"SELECT":case"WHERE":case"HAVING":case"LIMIT":case"OFFSET":case"FETCH":case"VALUES":case"RETURNING":case"WITH":case"SET":return 1;case"FROM":return b==="DELETE"||b==="DISTINCT"&&["IS","NOT"].includes(s(h-2))?0:1;case"GROUP":case"ORDER":return f==="BY"?2:0;case"UPDATE":return b==="DO"||b==="FOR"?0:1;case"DELETE":return f==="FROM"?2:1;case"INSERT":return f==="INTO"?2:1;case"UNION":case"INTERSECT":case"EXCEPT":return f==="ALL"||f==="DISTINCT"?2:1;case"ON":return f==="CONFLICT"?2:0;default:{if(x!=="JOIN"&&!Te.has(x))return 0;let g=h;for(;Te.has(s(g));)g+=1;return s(g)==="JOIN"?g-h+1:0}}},m=({from:h,to:x},b)=>{let f="";for(let g=h;g<x;g+=1){let v=e[g],y=f&&v.spaced?" ":"",S=a.get(g);v.kind==="open"&&S!==void 0&&["SELECT","WITH"].includes(s(g+1))?(f+=`${y}(
${u({from:g+1,to:S},b+1)}
${i(b)})`,g=S):f+=y+v.text}return f},p=({from:h,to:x},b)=>{let f=[],g=h;for(let v=h;v<x;v=o(v))v>g&&b(v)&&(f.push({from:g,to:v}),g=v);return f.push({from:g,to:x}),f},d=(h,x,b)=>{let f=x.from;h==="SELECT"&&s(f)==="DISTINCT"&&(f+=1,s(f)==="ON"&&e[f+1]?.kind==="open"&&(f=o(f+1)),h=m({from:x.from-1,to:f},b));let g=p({from:f,to:x.to},y=>e[y-1]?.kind==="comma").map(y=>m(y,b+1)).map(y=>y.replace(/,$/,"")),v=`${h} ${g.join(", ")}`;return g.length<2||!v.includes(`
`)&&i(b).length+v.length<=Se?i(b)+v:`${i(b)}${h}
${g.map(y=>i(b+1)+y).join(`,
`)}`},c=(h,x,b)=>{let f=`${h} ${m(x,b)}`,g=e[x.from]?.kind==="open"&&a.get(x.from)===x.to-1,v=g?{from:x.from+1,to:x.to-1}:x,y=!1,S=p(v,T=>{let R=s(T);return R==="BETWEEN"&&(y=!0),R!=="AND"&&R!=="OR"?!1:R==="AND"&&y?y=!1:!0});if(S.length<2||!f.includes(`
`)&&i(b).length+f.length<=Se)return i(b)+f;let E=S.map(T=>i(b+1)+m(T,b+1));return g?`${i(b)}${h} (
${E.join(`
`)}
${i(b)})`:`${i(b)}${h} ${E.join(`
`).trimStart()}`};function u({from:h,to:x},b){let f=[];for(let g=h;g<x;g=o(g)){let v=l(g);v&&(f.push(g),g+=v-1)}return f[0]!==h&&f.unshift(h),f.map((g,v)=>{let y=f[v+1]??x,S=l(g),E=e.slice(g,g+S).map(mt=>mt.text).join(" "),T={from:g+S,to:y},R=E.toUpperCase();return vt.has(R)&&T.from<T.to?d(E,T,b):wt.has(R)&&T.from<T.to?c(E,T,b):i(b)+[E,m(T,b)].filter(Boolean).join(" ")}).join(`
`)}return u({from:0,to:e.length},0)}function qe(t){let e="";for(let n of t.matchAll(ne)){let a=r(n[0]),s=n[1]?void 0:se.find((i,o)=>n[o+2]!==void 0);s==="word"&&yt.has(n[0].toUpperCase())?e+=`<span class="kw">${a}</span>`:s==="string"?e+=`<span class="str">${a}</span>`:s==="param"?e+=`<span class="param">${a}</span>`:s==="comment"?e+=`<span class="cm">${a}</span>`:e+=a}return e}var w=(t,e,n=`${e}s`)=>`${t} ${t===1?e:n}`,Ee=[["script","script"],["task","task"],["startup","startup"],["background","background run"]];function I(t){let e=new Set(Ee.map(([s])=>s)),n=Object.entries(t).filter(([s])=>!e.has(s)).reduce((s,[,i])=>s+(i??0),0),a=[...n?[w(n,"request")]:[],...Ee.flatMap(([s,i])=>t[s]?[w(t[s],i)]:[])];return a.length<=1?a[0]??w(0,"request"):`${a.slice(0,-1).join(", ")} and ${a.at(-1)}`}var Re="X-Query-Profiler";async function Q(t){try{return(await fetch(`${t}/api/profiles`,{method:"DELETE",headers:{[Re]:"1"}})).ok}catch{return!1}}async function k(t){try{let e=await fetch(t,{headers:{Accept:"application/json"}});return e.ok?await e.json():void 0}catch{return}}async function A(t,e={}){try{let n=await fetch(t,{...e,headers:{Accept:"application/json","Content-Type":"application/json",[Re]:"1"}}),a=await n.json().catch(()=>({}));return n.ok?{body:a}:{error:a.message??`the profiler answered ${n.status} (${a.error??"error"})`}}catch{return{error:"the profiler could not be reached."}}}var N=()=>({findings:{},estimates:{},measures:{},tabs:{},trials:{},open:new Set}),C={postgres:"PostgreSQL",mysql:"MySQL",mariadb:"MariaDB",sqlite:"SQLite"},Le={problem:0,warning:1,info:2},Ne=String.raw`^\s*(?:\/\*[\s\S]*?\*\/\s*)*\(?\s*`,kt=new RegExp(`${Ne}(?:SELECT|WITH|VALUES|TABLE|INSERT|UPDATE|DELETE|REPLACE|MERGE)\\b`,"i"),St=new RegExp(`${Ne}(?:SELECT|WITH)\\b`,"i"),Tt=/\bFOR\s+(?:NO\s+KEY\s+)?(?:UPDATE|SHARE|KEY\s+SHARE)\b|\bLOCK\s+IN\s+SHARE\s+MODE\b/i,Me=(t,e)=>`${t}:${e}`,F=t=>t.database!==void 0&&kt.test(t.sql),qt=t=>F(t)&&t.database?.provider!=="sqlite"&&St.test(t.sql)&&!Tt.test(t.sql);function Ce(t,e){let[n,...a]=[...t.findings[e.id]??[]].sort((s,i)=>Le[s.severity]-Le[i.severity]);return n?`<div class="clue ${n.severity}">${r(n.message)}${a.length?` <span class="more">and ${a.length} more</span>`:""}</div>`:""}var oe=t=>t.database?`<button class="explain-link" data-action="fix-open" data-id="${r(t.id)}">Fix the N+1 \u203A</button>`:"";function Oe(t){return F(t)?`<button class="explain-link" data-action="explain-open" data-id="${r(t.id)}">Explain \u203A</button>`:""}function je(t,e,n,a){let s=r(e.id),i=t.tabs[e.id],o=(c,u,h)=>`<button class="qtab${i===c?" on":""}" data-action="query-tab" data-tab="${c}" data-id="${s}">${u}<small>${h}</small></button>`,l=t.fixes&&"fixes"in t.fixes?t.fixes.fixes[e.id]?.options[0]:void 0,p=`<div class="qtabs">${[n>1?o("fix","Fix the N+1",l?ze(l):""):"",F(e)?o("explain","Explain plan","estimated"):"",qt(e)?o("measure","Measure it",i==="measure"?"ran it, rolled back":"runs it, rolled back"):""].join("")}<span class="spacer"></span><button class="link" data-action="copy" data-id="${s}">Copy runnable SQL</button><button class="close" data-action="query-close" data-id="${s}">Close \u2715</button></div>`,d=i==="fix"?Et(t,e,a):Lt(t,e,n);return`<tr class="tools"><td></td><td colspan="4">${p}${d}</td></tr>`}var ze=t=>`${w(t.queries,"query","queries")} instead of ${t.instead}`;function Et(t,e,n){let a=t.fixes;if(!a||"loading"in a)return'<div class="said">Reading the loop\u2026</div>';if("error"in a)return`<div class="said">Couldn't read the loop: ${r(a.error)}</div>`;let s=a.fixes[e.id];if(!s)return'<div class="said">No fix is known for this one.</div>';let i=(c,u)=>c?`${u}${r(D(c.file,n))}:${c.line}`:"",{varying:o,source:l}=s,m=o&&`${o.values.map(c=>r(JSON.stringify(c))).join(", ")}${o.count>o.values.length?", \u2026":""}`,p=[`<b>${r(s.operation)}</b> ran ${s.times} times${i(s.origin," from ")}`,o?`, once for each <span class="mono">${r(o.path)}</span>: ${m}.`:".",l?` They are the ${l.rows} rows <b>${r(l.operation)}</b> read just before${i(l.origin,", at ")}${s.relation?`: ${r(s.relation)} in your schema`:""}.`:""].join(""),d=s.options.map(c=>`<div class="h">${r(c.title)}<small>${ze(c)}</small></div>
      <pre class="fix-code">${c.lines.map(u=>`<span${u.added?' class="added"':""}>${Rt(u.text)}</span>`).join(`
`)}</pre>
      <div class="after"><span>${r(c.note??"")}</span>${ie(c.lines.map(u=>u.text).join(`
`))}</div>`);return`<div class="said"><span>${p}</span></div>${s.note?`<div class="said"><span>${r(s.note)}</span></div>`:""}${d.join("")}`}var Rt=t=>t.split(/("(?:[^"\\]|\\.)*"|\/\*.*?\*\/|\/\/.*$)/).map((e,n)=>n%2?`<span class="${e.startsWith('"')?"str":"cm"}">${r(e)}</span>`:r(e)).join("");function Lt(t,e,n){let a=t.tabs[e.id];if(!F(e))return`<div class="said">${e.database?"The database has no plan for this statement.":"The connection that ran this query is not one the profiler can ask."}</div>`;if(!a)return'<div class="said">Explain plan asks the database for its estimate, without running the query. Measure it runs a read in a transaction that is rolled back.</div>';let s=(a==="explain"?t.estimates:t.measures)[e.id];if(!s||"loading"in s)return`<div class="said">${a==="measure"?"Running it in a transaction that is rolled back\u2026":"Asking the database\u2026"}</div>`;if("error"in s)return`<div class="said">Couldn't get the plan: ${r(s.error)}</div>`;let{analysis:i}=s,o=i.plan,l=`<b>${C[i.engine]} ${r(i.version)}</b>`,m=n>1?` \xB7 for the first of the ${n}`:"",p=o?o.measured?" \xB7 measured, in a transaction rolled back":o.generic?" \xB7 estimated, without the parameters' values":o.approximate?" \xB7 estimated, with stand-ins for hidden values":" \xB7 estimated, not run":"",d=`raw:${e.id}:${a}`,c=o?`<button class="link" data-action="section" data-key="${r(d)}">${t.open.has(d)?"Hide the database's plan":"Show the database's plan"}</button>`:"",u=`<div class="said"><span>${l}${m}${p}</span>${c}</div>`;if(!o)return`${u}<div class="said">${r(i.noPlan?.message??"No plan.")}</div>${Pe(t,e,i,a)}`;let h=new Set(i.findings.map(v=>v.step)),x=[],b=0,f=(v,y)=>{for(let S of v)x.push(Pt(S,y,h.has(b))),b+=1,f(S.children,y+1)};f(o.steps,0);let g=t.open.has(d)?`<pre class="raw-plan mono">${r(o.raw)}</pre>`:"";return`${u}${g}<div class="steps">${x.join("")}</div>${Pe(t,e,i,a)}`}function Pt(t,e,n){let a=t.relation??t.table,s=[a?`<b>${r(a)}</b>`:"",t.index?`<span class="detail mono">${r(t.index)}</span>`:"",t.lookup?`<span class="detail mono">${r(t.lookup)}</span>`:"",t.filter?`<span class="detail mono">filter: ${r(t.filter)}</span>`:"",t.keys?.length?`<span class="detail mono">${r(t.keys.join(", "))}</span>`:"",t.temporary?'<span class="badge plain">temporary</span>':"",t.onDisk?'<span class="badge problem">on disk</span>':""].filter(Boolean),i=t.notes?.length?`<span class="notes">${r(t.notes.join(" \xB7 "))}</span>`:"",o=t.measured,l=o?`${Ae(o.rows)}${o.loops>1?` \xB7 ${o.loops} loops`:""}${o.ms===void 0?"":` \xB7 ${$(o.ms)}`}`:t.rows===void 0?"":`~${Ae(t.rows)}${t.cost===void 0?"":` \xB7 cost ${ae(t.cost).toLocaleString("en-US")}`}`;return`<div class="step${n?" flagged":""}"><span class="tree mono" style="padding-left:${e*14}px">${e?"\u2514\u2500":""}</span>${It(t)}<span class="what">${s.join(" ")}${i}</span><span class="rows">${l}</span></div>`}function It(t){switch(t.access){case"full":return'<span class="badge problem">Reads every row</span>';case"automatic-index":return'<span class="badge problem">Builds an index</span>';case"index-full":return'<span class="badge warning">Reads the whole index</span>';case"index":case"index-only":case"unique":return'<span class="badge index">Uses index</span>';default:return`<span class="badge plain">${r(t.label)}</span>`}}function Pe(t,e,n,a){let s=n.findings.filter(d=>d.about==="query"),i=n.findings.filter(d=>d.about==="table"),o=[...new Set(i.map(d=>d.table).filter(Boolean))],l=`table:${e.id}:${a}`,m=s.length?`<div class="h">What it finds</div>${s.map((d,c)=>Ie(t,e,n,d,`${a}${c}`)).join("")}`:'<div class="said">Nothing to fix in how it reads.</div>',p=i.length?`<div class="fold"><button class="link" data-action="section" data-key="${r(l)}">${t.open.has(l)?"\u25BE":"\u25B8"}</button> <b>About the table${o.length>1?"s":""} ${r(o.join(", "))}</b> \xB7 ${i.length} note${i.length>1?"s":""}, whatever the query <button class="link" data-action="section" data-key="${r(l)}">${t.open.has(l)?"Hide":"Show"}</button></div>${t.open.has(l)?i.map((d,c)=>Ie(t,e,n,d,`${a}t${c}`)).join(""):""}`:"";return m+p}function Ie(t,e,n,a,s){let i=a.docs?`<a class="docs" href="${r(a.docs)}" target="_blank" rel="noopener">${C[n.engine]} manual</a>`:"<span></span>";return`<div class="find"><span><span class="badge ${a.severity}">${a.severity}</span></span><div class="what"><span class="msg">${r(a.message)}</span>${At(t,e,n,a,s)}</div>${i}</div>`}function At(t,e,n,a,s){let i=a.fix;if(!i)return"";let o=`sql:${e.id}:${s}`,l=i.prisma??i.sql,m=[l?ie(l):"",i.prisma&&i.sql?`<button class="link" data-action="section" data-key="${r(o)}">${t.open.has(o)?"Hide SQL":"Show SQL"}</button>`:""],p=i.index!==void 0&&i.sql!==void 0,d=n.engine==="postgres"||n.engine==="sqlite",c=p?Nt(t,e,i.index,d):{link:"",result:""},u=l?`<div class="line"><span class="mono">${r(l)}</span>${m.join("")}${c.link}</div>`:c.link?`<div class="line">${c.link}</div>`:"",h=i.prisma&&i.sql&&t.open.has(o)?`<div class="line"><span class="mono">${r(i.sql)}</span>${ie(i.sql)}</div>`:"";return`<span class="fix">${r(i.text)}</span>${u}${h}${c.result}`}function Nt(t,e,n,a){if(!a)return{link:'<span class="sub">Try this index: MySQL and MariaDB commit a CREATE INDEX at once, so it cannot be tried and undone.</span>',result:""};let s=t.trials[Me(e.id,n)],i=s!==void 0&&"loading"in s,o=`<button class="link" data-action="trial" data-id="${r(e.id)}" data-index="${r(n)}"${i?" disabled":""}>${i?"Trying\u2026":"Try this index"}</button>`;if(!s||i)return{link:o,result:""};if("error"in s)return{link:o,result:`<div class="tried failed">Couldn't try it: ${r(s.error)}</div>`};let{trial:l}=s,m=De(l.plan.steps),p=l.before!==void 0&&l.after!==void 0?`, cost ${ae(l.before).toLocaleString("en-US")} \u2192 ${ae(l.after).toLocaleString("en-US")}`:"",d=l.used?`\u2713 With the index, the database uses it${m?`: ${r(m.label)}`:""}${p}.`:l.inconclusive?r(l.inconclusive):"With the index, the database still does not use it for this query.",c=l.used?"":l.inconclusive?" inconclusive":" unused";return{link:o,result:`<div class="tried${c}">${d} <span class="sub">Created and rolled back in a transaction: your database is as it was.</span></div>`}}var De=t=>{for(let e of t){if(e.kind==="read"&&e.index)return e;let n=De(e.children);if(n)return n}},Ae=t=>{let e=Math.round(t);return`${e.toLocaleString("en-US")} ${e===1?"row":"rows"}`},ae=t=>t>=100?Math.round(t):Math.round(t*100)/100,ie=t=>`<button class="link" data-action="copy-text" data-copy="${r(t)}">Copy</button>`;function Mt(t,e,n,a){e.token&&(e.toQueries?.(),e.expand(n,!0),t.tabs[n]="fix",t.fixes||He(t,e.base,e.token,a))}function re(t,e,n,a){e.token&&(e.expand(n,!0),t.tabs[n]="explain",t.estimates[n]||Qe(t,e.base,e.token,n,"explain",a))}function V(t,e,n,a){let s=t.dataset.id,{base:i,token:o}=n;switch(t.dataset.action){case"explain-open":return s&&re(e,n,s,a),a(),!0;case"fix-open":return s&&Mt(e,n,s,a),a(),!0;case"query-tab":{let l=t.dataset.tab;return!s||!o||(e.tabs[s]===l?delete e.tabs[s]:l==="fix"?(e.tabs[s]=l,e.fixes||He(e,i,o,a)):(e.tabs[s]=l,(l==="explain"?e.estimates:e.measures)[s]||Qe(e,i,o,s,l,a)),a()),!0}case"query-close":return s&&(delete e.tabs[s],n.expand(s,!1)),a(),!0;case"trial":{let l=t.dataset.index;if(!s||!o||!l)return!0;let m=Me(s,l);return e.trials[m]={loading:!0},a(),A(`${i}/api/profiles/${o}/queries/${s}/trial`,{method:"POST",body:JSON.stringify({index:l})}).then(p=>{e.trials[m]="error"in p?p:"problem"in p.body?{error:p.body.message}:{trial:p.body},a()}),!0}case"section":{let l=t.dataset.key,m=new Set(e.open);return m.delete(l)||m.add(l),e.open=m,a(),!0}case"copy-text":return navigator.clipboard.writeText(t.dataset.copy??"").then(()=>t.textContent="Copied"),!0;default:return!1}}async function He(t,e,n,a){t.fixes={loading:!0},a();let s=await A(`${e}/api/profiles/${n}/fixes`);t.fixes="error"in s?s:{fixes:s.body},a()}async function Qe(t,e,n,a,s,i){let o=s==="explain"?t.estimates:t.measures;o[a]={loading:!0};let l=await A(`${e}/api/profiles/${n}/queries/${a}/analysis${s==="measure"?"?measure=1":""}`);o[a]="error"in l?l:{analysis:l.body},i()}async function U(t,e){try{let n=await fetch(`${t}/api/profiles/${e}/findings`,{headers:{Accept:"application/json"}});return n.ok?await n.json():{}}catch{return{}}}function W(t,{onProfile:e,onResume:n,onClear:a}){let s,i=!1,o=()=>{document.hidden?(s?.close(),s=void 0,i=!0):s||(s=new EventSource(t),s.addEventListener("profile",l=>e(JSON.parse(l.data))),s.addEventListener("clear",()=>a()),s.addEventListener("open",()=>{i&&n(),i=!1}),s.addEventListener("error",()=>i=!0))};return document.addEventListener("visibilitychange",o),o(),()=>{document.removeEventListener("visibilitychange",o),s?.close()}}function K(t,e,n=1/0){let a=new Map;for(let s of[...t,...e])a.has(s.token)||a.set(s.token,s);return[...a.values()].sort((s,i)=>Fe(i)-Fe(s)).slice(0,n)}var Fe=t=>t.startedAt+(t.durationMs??0);var Ct=`
  --bg: #0d0f14; --chrome: #131722; --ink: #e6e9f2; --ink-2: #9aa3b8; --ink-3: #7f889c; --line: #252b3a;
  --accent: #7c9cff; --ok: #7ee2a8; --ok-soft: #0f2a1b; --bad: #ff8a80; --bad-soft: #3b0d0d;
  --warn: #f5b041; --warn-soft: #2a1f0a; --warn-row: #17140c; --bar: #7c9cff;
  --warn-mark: #f5b041; --bad-mark: #ff8a80; --shadow: 0 -8px 24px rgb(0 0 0 / 0.45);
  color-scheme: dark;`,Ve=`
  --bg: #ffffff; --chrome: #f5f6f9; --ink: #0d0f14; --ink-2: #4a5263; --ink-3: #7f889c; --line: #e3e6ee;
  --accent: #2f52d6; --ok: #146c43; --ok-soft: #dcf5e6; --bad: #b42318; --bad-soft: #fde4e1;
  --warn: #9a5800; --warn-soft: #fbf0dc; --warn-row: #fffaf0; --bar: #2f52d6;
  --warn-mark: #f59e0b; --bad-mark: #dc2626; --shadow: 0 -8px 24px rgb(13 15 20 / 0.08);
  color-scheme: light;`,le=`
:host {${Ct}
  all: initial;
  font: 13px/1.45 ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
  color: var(--ink);
}
:host([data-theme="light"]) {${Ve}
}
@media (prefers-color-scheme: light) {
  :host([data-theme="system"]) {${Ve}
  }
}
* { box-sizing: border-box; }
button { font: inherit; color: inherit; background: none; border: 0; padding: 0; cursor: pointer; }
a { color: var(--accent); text-decoration: none; }
a:hover { text-decoration: underline; }
code, .mono { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font-size: 12px; }

.strip {
  position: fixed; left: 0; right: 0; bottom: 0; z-index: 2147483600;
  height: 34px; display: flex; align-items: center; gap: 18px;
  padding: 0 12px; background: var(--chrome); border-top: 1px solid var(--line);
  user-select: none; white-space: nowrap;
}
.summary { flex: 1; min-width: 0; height: 100%; display: flex; align-items: center; gap: 18px; text-align: left; }
.strip .url { color: var(--ink-2); overflow: hidden; text-overflow: ellipsis; max-width: 32vw; }
.strip b { font-weight: 650; }
.spacer { flex: 1; }
.status { padding: 2px 10px; border-radius: 999px; font-weight: 650; font-size: 12px; }
.tone-ok { background: var(--ok-soft); color: var(--ok); }
.tone-warn { background: var(--warn-soft); color: var(--warn); }
.tone-bad { background: var(--bad-soft); color: var(--bad); }
.tone-muted { background: var(--line); color: var(--ink-2); }
.dot { display: inline-block; width: 8px; height: 8px; border-radius: 50%; background: var(--warn-mark); margin-right: 6px; vertical-align: 1px; }
.dot.bad { background: var(--bad-mark); }
.chip { color: var(--ink-2); padding: 3px 8px; border-radius: 6px; }
.chip:hover, .chip.on { background: var(--line); color: var(--ink); }
.brand { display: inline-flex; align-items: center; gap: 6px; font-weight: 650; color: var(--ink-2); }
.brand svg { width: 15px; height: 15px; }
.themes { display: inline-flex; border: 1px solid var(--line); border-radius: 6px; overflow: hidden; font-weight: 500; }
.themes button { padding: 1px 8px; font-size: 11.5px; color: var(--ink-2); }
.themes button + button { border-left: 1px solid var(--line); }
.themes button:hover { color: var(--ink); }
.themes button.on { background: var(--line); color: var(--ink); }
.tabs .themes, .unit { display: none; }
.summary { overflow: hidden; }
.chip, .brand, .strip .themes { flex: none; }

.panel {
  position: fixed; left: 0; right: 0; bottom: 34px; z-index: 2147483500;
  display: flex; flex-direction: column; background: var(--bg);
  border-top: 1px solid var(--line); box-shadow: var(--shadow);
}
.handle { height: 10px; cursor: ns-resize; display: grid; place-items: center; flex: none; }
.handle::after { content: ""; width: 56px; height: 4px; border-radius: 4px; background: var(--line); }
.tabs { display: flex; align-items: center; gap: 4px; padding: 0 16px; border-bottom: 1px solid var(--line); flex: none; }
.tab { padding: 9px 12px; color: var(--ink-2); border-bottom: 2px solid transparent; margin-bottom: -1px; }
.tab.on { color: var(--ink); font-weight: 650; border-color: var(--accent); }
.tab:hover { color: var(--ink); }
.tabs .spacer { flex: 1; }
.body { overflow: auto; flex: 1; padding: 4px 16px 16px; }
.empty { color: var(--ink-3); padding: 24px 0; text-align: center; }

table { width: 100%; border-collapse: collapse; }
th { text-align: left; font-size: 12px; font-weight: 650; color: var(--ink-2); padding: 10px 8px 8px; border-bottom: 1px solid var(--line); white-space: nowrap; }
td { padding: 9px 8px; border-bottom: 1px solid var(--line); vertical-align: top; }
td.num { color: var(--ink-3); width: 1%; }
tr.warn td { background: var(--warn-row); }
tr.child td { background: transparent; padding-left: 28px; }
.sql { word-break: break-word; }
.sql.clip { display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; cursor: pointer; }
/* An open query: laid out over lines, as it would be written by hand. */
.sql.formatted { white-space: pre-wrap; line-height: 1.55; cursor: pointer; }
.sql .kw { color: var(--accent); }
.sql .str { color: var(--ok); }
.sql .param { color: var(--warn); }
.sql .cm { color: var(--ink-3); }
.sub { color: var(--ink-2); font-size: 12px; margin-top: 3px; }
.badge { display: inline-block; font-size: 11.5px; font-weight: 650; padding: 1px 8px; border-radius: 999px; margin-left: 8px; vertical-align: 1px; }
.badge.n1, .badge.duplicate { background: var(--warn-soft); color: var(--warn); }
.badge.slow, .badge.error { background: var(--bad-soft); color: var(--bad); }
.dur { width: 160px; white-space: nowrap; }
.meter { height: 5px; border-radius: 3px; background: var(--bar); margin-top: 6px; min-width: 4px; }
.meter.slow { background: var(--bad-mark); }
.meter.n1 { background: var(--warn-mark); }
.origin { width: 1%; white-space: nowrap; }
.origin .sub a { color: var(--ink-3); }
table.requests tr { cursor: pointer; }
table.requests tr:hover td, table.requests tr.on td { background: var(--chrome); }
table.requests tr.main td { font-weight: 600; }
/* The page's calls hang from a faint line: a branch and a dot each, the line ending at the last one. */
table.requests tr.child td { border-bottom: 0; padding-left: 8px; }
table.requests tr.child td:first-child { position: relative; padding-left: 36px; }
.branch { position: absolute; left: 16px; top: 0; bottom: 0; width: 16px; }
.branch::before { content: ""; position: absolute; left: 0; top: 0; bottom: 0; border-left: 1px solid var(--line); }
.branch.last::before { bottom: calc(100% - 19px); }
.branch::after { content: ""; position: absolute; left: 0; top: 19px; width: 11px; border-top: 1px solid var(--line); }
.branch i { position: absolute; left: 10px; top: 16px; width: 7px; height: 7px; border-radius: 50%; background: var(--bg); border: 1px solid var(--ink-3); }
tr.child.on .branch i { background: var(--accent); border-color: var(--accent); }
.actions { margin-top: 6px; display: flex; gap: 12px; }
.actions button { color: var(--accent); font-size: 12px; }
.actions button.on { font-weight: 650; }

/* What the SQL alone shows, under a closed row, and the way into its plan. */
.clue { display: flex; align-items: baseline; gap: 6px; margin-top: 5px; font-size: 12px; color: var(--warn); }
.clue::before { content: ""; flex: none; width: 7px; height: 7px; border-radius: 50%; background: var(--warn-mark); transform: translateY(-1px); }
.clue.info { color: var(--ink-2); }
.clue.info::before { background: var(--ink-3); }
.clue.problem { color: var(--bad); }
.clue.problem::before { background: var(--bad-mark); }
.clue .more { color: var(--ink-3); }
.meta { display: flex; justify-content: space-between; align-items: baseline; gap: 16px; }
.explain-link { color: var(--accent); font-weight: 600; font-size: 12.5px; white-space: nowrap; margin-top: 3px; }
.explain-link:hover, .qtabs .link:hover, .tools .link:hover { text-decoration: underline; }
tr.open > td { border-bottom: 0; }

/* A query's tools: a row of their own, the table's whole width. Flat: lines and text, no boxes. */
tr.tools > td { padding: 2px 8px 20px; border-bottom: 1px solid var(--line); }
.qtabs { display: flex; align-items: baseline; border-bottom: 1px solid var(--line); position: sticky; top: 0; background: var(--bg); z-index: 1; }
.qtab { padding: 8px 0 9px; margin-right: 22px; color: var(--ink-2); border-bottom: 2px solid transparent; margin-bottom: -1px; font-weight: 600; }
.qtab:hover { color: var(--ink); }
.qtab.on { color: var(--ink); border-color: var(--accent); }
.qtab small { font-weight: 400; color: var(--ink-3); margin-left: 6px; font-size: 12px; }
.qtabs .spacer { flex: 1; }
.qtabs .link { color: var(--accent); font-size: 12.5px; margin-left: 18px; }
.qtabs .close { color: var(--ink-2); font-size: 12.5px; margin-left: 18px; }
.tools .link { color: var(--accent); }
.tools .link:disabled { color: var(--ink-3); cursor: default; text-decoration: none; }
.said { display: flex; justify-content: space-between; gap: 12px; margin: 14px 0 6px; color: var(--ink-2); font-size: 12px; }
.said b { color: var(--ink); font-weight: 650; }
.tools .h { font-size: 11.5px; font-weight: 650; color: var(--ink-3); text-transform: uppercase; letter-spacing: .05em; margin: 16px 0 2px; }
.tools .h small { text-transform: none; letter-spacing: 0; font-weight: 400; font-size: 12px; color: var(--ink-2); margin-left: 8px; }
.fix-code { margin: 6px 0 0; padding: 10px 14px; background: var(--chrome); border-radius: 6px; font: 12px/1.6 ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; white-space: pre; overflow-x: auto; color: var(--ink); }
.fix-code .added { color: var(--ok); }
.fix-code .str { color: var(--ok); }
.fix-code .cm { color: var(--ink-3); }
.after { display: flex; justify-content: space-between; align-items: baseline; gap: 16px; margin-top: 6px; font-size: 12px; color: var(--ink-2); }
.links { display: flex; gap: 14px; }
td.rows { white-space: nowrap; font-variant-numeric: tabular-nums; }
.tools .badge { margin-left: 0; }
.badge.problem { background: var(--bad-soft); color: var(--bad); }
.badge.warning { background: var(--warn-soft); color: var(--warn); }
.badge.info, .badge.plain { background: var(--chrome); color: var(--ink-2); }
.badge.index { background: var(--ok-soft); color: var(--ok); }
.step { display: grid; grid-template-columns: auto auto 1fr auto; gap: 10px; align-items: baseline; padding: 6px 0; border-bottom: 1px solid var(--line); }
.step:last-child { border-bottom: 0; }
.step.flagged .what b { text-decoration: underline wavy var(--warn-mark); text-underline-offset: 3px; }
.step .tree { color: var(--ink-3); font-size: 12px; }
.step .detail { color: var(--ink-2); margin-left: 4px; }
.step .notes { display: block; color: var(--ink-3); font-size: 12px; margin-top: 2px; }
.step .notes:first-child { margin-top: 0; }
.step .rows { color: var(--ink-3); font-size: 12px; white-space: nowrap; font-variant-numeric: tabular-nums; }
.find { display: grid; grid-template-columns: 76px 1fr auto; gap: 10px; padding: 10px 0; border-bottom: 1px solid var(--line); }
.find:last-child { border-bottom: 0; }
.find .what { display: grid; gap: 5px; }
.find .fix { color: var(--ink-2); font-size: 12.5px; }
.find .line { display: flex; flex-wrap: wrap; gap: 4px 18px; align-items: baseline; font-size: 12.5px; }
.find .line .mono { color: var(--ink); white-space: pre-wrap; word-break: break-word; }
.find .docs { color: var(--accent); font-size: 12px; white-space: nowrap; }
.tried { color: var(--ok); font-size: 12.5px; }
.tried.unused, .tried.failed { color: var(--warn); }
.tried.inconclusive { color: var(--ink-2); }
.tried .sub { color: inherit; opacity: .85; margin: 0; }
.fold { margin-top: 12px; color: var(--ink-2); font-size: 12.5px; }
.fold b { color: var(--ink); font-weight: 650; }
.raw-plan { margin: 6px 0 8px; padding: 10px 0; border-top: 1px solid var(--line); border-bottom: 1px solid var(--line); font-size: 11.5px; line-height: 1.5; white-space: pre; overflow-x: auto; max-height: 360px; }

.timeline { display: grid; grid-template-columns: minmax(140px, 220px) 1fr; column-gap: 12px; row-gap: 8px; padding-top: 12px; }
.axis { position: relative; height: 18px; color: var(--ink-3); font-size: 11.5px; }
.axis span { position: absolute; transform: translateX(-50%); }
.axis span:first-child { transform: none; }
.axis span:last-child { transform: translateX(-100%); }
.track { position: relative; height: 16px; background-image: linear-gradient(to right, var(--line) 1px, transparent 1px); background-size: 25% 100%; }
.track i { position: absolute; top: 3px; height: 10px; border-radius: 2px; background: var(--bar); min-width: 3px; }
.track i.slow { background: var(--bad-mark); }
.track i.n1 { background: var(--warn-mark); }
.track i.raw { background: var(--ink-3); }
.label { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.hint { color: var(--ink-3); font-size: 12px; margin-top: 12px; }

dl { display: grid; grid-template-columns: max-content 1fr; gap: 8px 24px; margin: 16px 0; }
dt { color: var(--ink-2); }
dd { margin: 0; }

.recent {
  position: fixed; right: 12px; bottom: 40px; z-index: 2147483647; width: min(380px, calc(100vw - 24px)); max-height: 50vh; overflow: auto;
  background: var(--bg); border: 1px solid var(--line); border-radius: 8px; box-shadow: var(--shadow); padding: 6px;
}
.recent > button { display: block; width: 100%; text-align: left; padding: 8px 10px; border-radius: 6px; }
.recent > button:hover, .recent > button.on { background: var(--chrome); }
.recent-head { display: flex; align-items: center; justify-content: space-between; padding: 4px 10px 6px; color: var(--ink-2); font-size: 12px; }
.clear { color: var(--ink-2); padding: 3px 9px; border-radius: 6px; font-size: 12px; }
.clear:hover { color: var(--bad); background: var(--bad-soft); }
.recent .sub { margin-top: 1px; }

.pill {
  position: fixed; right: 12px; bottom: 12px; z-index: 2147483600; display: inline-flex; align-items: center; gap: 8px;
  padding: 6px 12px; border-radius: 999px; background: var(--chrome); border: 1px solid var(--line); box-shadow: var(--shadow);
  font-size: 12px; color: var(--ink-2);
}

/* A narrow screen: the strip keeps what happened, the theme moves into the panel, and each table
   row folds into lines, the SQL or name first. */
@media (max-width: 720px) {
  .strip, .summary { gap: 10px; }
  .strip { padding: 0 8px; }
  .strip .themes, .brand-name, .panel thead, .panel td.num, .panel td .meter, .panel td.origin .sub { display: none; }
  .strip .url { max-width: none; }
  .panel .tabs { overflow-x: auto; scrollbar-width: none; padding: 0 8px; }
  .tab, .tabs > a { white-space: nowrap; flex: none; }
  .tabs .themes { display: inline-flex; flex: none; margin-left: 12px; }
  .panel table, .panel tbody, .panel td { display: block; }
  .panel tr { display: flex; flex-wrap: wrap; align-items: baseline; gap: 2px 12px; padding: 8px 2px; border-bottom: 1px solid var(--line); }
  .panel tr.tools { display: block; padding: 0; }
  .panel td { padding: 0; border: 0; width: auto; }
  .panel tr.warn { background: var(--warn-row); }
  .panel tr.warn td { background: none; }
  .panel tr > td:nth-child(2) { flex-basis: 100%; order: -1; }
  .unit { display: inline; }
}
@media (max-width: 480px) {
  .summary .db, .summary .word, .paren { display: none; }
}
`,Ue=`${le}
:host { display: block; min-height: 100vh; background: var(--bg); }
.app { display: grid; grid-template-columns: 340px minmax(0, 1fr); min-height: 100vh; }
.side {
  position: sticky; top: 0; height: 100vh; overflow: auto; display: flex; flex-direction: column; gap: 12px;
  padding: 16px 14px; background: var(--chrome); border-right: 1px solid var(--line);
}
.brand-row { display: flex; align-items: center; gap: 8px; font-weight: 700; font-size: 15px; }
.brand-row svg { width: 18px; height: 18px; }
.switch { display: flex; gap: 4px; }
.switch a { padding: 5px 12px; border-radius: 6px; color: var(--ink-2); }
.switch a:hover { text-decoration: none; color: var(--ink); }
.switch a.on { background: var(--bg); color: var(--ink); font-weight: 650; box-shadow: inset 0 0 0 1px var(--line); }
.switch .clear { margin-left: auto; }
.filter { font: inherit; padding: 8px 10px; border: 1px solid var(--line); border-radius: 6px; background: var(--bg); color: var(--ink); }
.list { display: flex; flex-direction: column; gap: 6px; }
.item { display: block; color: var(--ink); }
.item:hover { text-decoration: none; }
.group > .item { padding: 10px 12px; border: 1px solid var(--line); border-radius: 8px; background: var(--bg); }
.group > .item:hover { border-color: var(--ink-3); }
.group > .item.on { border-color: var(--accent); box-shadow: inset 0 0 0 1px var(--accent); }
/* Same drawing as the bar: a faint line drops from the page's box, with a branch and a dot to each call. */
.calls-tree { list-style: none; margin: 0 0 0 16px; padding: 0; }
.calls-tree li { position: relative; }
.calls-tree li::before { content: ""; position: absolute; left: 0; top: 0; bottom: 0; border-left: 1px solid var(--line); }
.calls-tree li:last-child::before { bottom: calc(100% - 17px); }
.calls-tree li::after { content: ""; position: absolute; left: 0; top: 17px; width: 11px; border-top: 1px solid var(--line); }
.item.child { padding: 7px 0 7px 26px; }
.item.child .node { position: absolute; left: 10px; top: 14px; width: 7px; height: 7px; border-radius: 50%; background: var(--chrome); border: 1px solid var(--ink-3); }
.item.child:hover .mono { color: var(--accent); }
.item.child.on .node { background: var(--accent); border-color: var(--accent); }
.item.child.on .mono { color: var(--accent); }
.main { padding: 24px 32px 48px; min-width: 0; }
.head { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; }
h1 { font-size: 22px; line-height: 1.25; margin: 0 0 4px; font-weight: 750; overflow-wrap: anywhere; }
h2 { font-size: 14px; margin: 28px 0 6px; }
.button { border: 1px solid var(--line); border-radius: 8px; padding: 7px 14px; color: var(--ink); white-space: nowrap; }
.button:hover { text-decoration: none; background: var(--chrome); }
.cards { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; margin: 20px 0 8px; }
.card { border: 1px solid var(--line); border-radius: 10px; padding: 14px 16px; color: var(--ink-2); }
.card b { display: block; font-size: 22px; color: var(--ink); font-variant-numeric: tabular-nums; }
.card.warn { border-color: var(--warn-mark); }
.calls { display: flex; flex-wrap: wrap; gap: 8px; margin: 8px 0 4px; }
.calls a { border: 1px solid var(--line); border-radius: 999px; padding: 3px 10px; font-size: 12px; color: var(--ink); }
.page .tabs { padding: 0; margin-top: 16px; }
.content { padding-top: 4px; }
/* The session's analysis, on top of Stats: flat, like a query's tools. */
.session-head { display: flex; justify-content: space-between; align-items: baseline; gap: 16px; }
.analyze { color: var(--accent); font-weight: 600; font-size: 12.5px; white-space: nowrap; }
.analyze:hover { text-decoration: underline; }
.analyze:disabled { color: var(--ink-3); cursor: default; text-decoration: none; }
.session .lead { color: var(--ink-2); font-size: 12.5px; max-width: 90ch; }
.session .lead b { color: var(--ink); font-weight: 650; }
.session h3 { font-size: 13px; margin: 22px 0 4px; }
.session .h { font-size: 11.5px; font-weight: 650; color: var(--ink-3); text-transform: uppercase; letter-spacing: .05em; margin: 18px 0 2px; }
.session .badge { margin-left: 0; }
.session td.n { width: 1%; white-space: nowrap; font-variant-numeric: tabular-nums; }
.session .link { color: var(--accent); }
.session .link:hover { text-decoration: underline; }
.session .on-table { color: var(--ink-2); font-size: 12px; margin-left: 8px; }
.session .acts { display: flex; flex-wrap: wrap; gap: 4px 16px; margin-top: 4px; font-size: 12px; }
.session .routes { color: var(--ink-2); }
.session .line { display: flex; flex-wrap: wrap; gap: 4px 18px; align-items: baseline; margin-top: 6px; font-size: 12.5px; }
.session .line .mono { white-space: pre-wrap; word-break: break-word; }
.shape { display: grid; grid-template-columns: minmax(0, 1fr) auto auto; gap: 14px; align-items: baseline; padding: 7px 0; margin-top: 6px; border-top: 1px solid var(--line); font-size: 12px; }
.shape .sql { cursor: auto; color: var(--ink-2); }
.shape .sub { margin: 0; white-space: nowrap; }
@media (max-width: 800px) {
  .app { grid-template-columns: 1fr; }
  .side { position: static; height: auto; }
  .cards { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .main { padding: 20px 16px 40px; }
}
`;var We="ef-query-profiler:theme",Ke=[["dark","Dark"],["light","Light"],["system","Auto"]],de=t=>Ke.some(([e])=>e===t);function G(t){let e=null;try{e=localStorage.getItem(We)}catch{}return de(e)?e:de(t.dataset.theme)?t.dataset.theme:"dark"}function _(t,e){t.dataset.theme=e;try{localStorage.setItem(We,e)}catch{}}var O=t=>`<span class="themes" role="group" aria-label="Theme">${Ke.map(([e,n])=>`<button type="button" data-action="theme" data-choice="${e}" aria-pressed="${e===t}"${e===t?' class="on"':""}>${n}</button>`).join("")}</span>`,B=t=>de(t.dataset.choice)?t.dataset.choice:void 0;function Ge(t,e){let n=Symbol.for("ef-query-profiler.tracker"),a=window,s=a[n];if(s)return s;let i={page:e,listeners:new Set};a[n]=i;let o=window.fetch.bind(window);return window.fetch=async(l,m)=>{let p=new Request(l,m),d=new URL(p.url),c=i.page;if(d.origin!==location.origin||d.pathname.startsWith(t)||!c)return o(p);let u=new Headers(p.headers);u.set("X-Debug-Parent",c);let h=await o(new Request(p,{headers:u})),x=h.headers.get("X-Debug-Token");if(x){let b=d.pathname.replace(/\.data$/,"").replace(/^\/(_root|_)$/,"/");for(let f of i.listeners)f({token:x,path:b})}return h},i}var j='<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><ellipse cx="8" cy="3.5" rx="5.5" ry="2"/><path d="M2.5 3.5v9c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2v-9"/><path d="M2.5 8c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2"/></svg>';function Y(t,e,n){switch(n){case"queries":return jt(t,e);case"operations":return Dt(t,e);case"timeline":return Qt(e);case"warnings":return Vt(t,e);case"request":return Wt(t,e)}}var Z=(t,e,n)=>e==="request"&&!q(t)?"Run":n,J=t=>t.model?`${t.model}.${t.action}`:t.action,Be=(t,e)=>e.opId?t.operations.find(n=>n.id===e.opId):void 0,Je=(t,e)=>e.origin??Be(t,e)?.origin,Ot=(t,e)=>t.warnings.filter(n=>n.queryIds.includes(e.id)),ce=(t,e)=>{let n=JSON.stringify(t)??"";return n.length>e?`${n.slice(0,e)}\u2026`:n};function pe(t,e){let n=e?.[0];if(!n)return'<td class="origin"><span class="sub">\u2013</span></td>';let a=we(n,t.editor);return`<td class="origin"><span class="mono">${r(D(n.file,t.root))}:${n.line}</span>${a?`<div class="sub"><a href="${r(a)}">open in editor</a></div>`:""}</td>`}function ue(t){let e=t.warnings.filter(s=>s.kind==="n+1"),n=new Set,a=[];for(let s of t.queries){let i=e.find(o=>o.queryIds.includes(s.id));i?n.has(i)||(n.add(i),a.push({queries:t.queries.filter(o=>i.queryIds.includes(o.id)),repeated:!0})):a.push({queries:[s],repeated:!1})}return a}function jt(t,e){if(!e.queries.length)return'<div class="empty">No queries in this request.</div>';let n=Math.max(...e.queries.map(s=>s.durationMs??0),1);return`<table><thead><tr><th>#</th><th>SQL \xB7 operation</th><th>Rows</th><th>Duration</th><th>Origin</th></tr></thead><tbody>${ue(e).map((s,i)=>{let[o]=s.queries,l=t.expanded.has(o.id),m=Be(e,o),p=new Set(s.queries.flatMap(f=>Ot(e,f).map(g=>g.kind))),d=[s.repeated?`<span class="badge n1">N+1 \xD7${s.queries.length}</span>`:"",p.has("duplicate")?'<span class="badge duplicate">duplicate</span>':"",p.has("slow")?'<span class="badge slow">slow</span>':"",s.queries.some(f=>f.error)?'<span class="badge error">error</span>':""].join(""),c=m?J(m):o.txId?`transaction ${o.txId}`:"EF Core",u=s.repeated?`${s.queries.length} times from the same place`:o.params.length?`params ${r(ce(o.params,120))}`:"",h=s.queries.reduce((f,g)=>f+(g.durationMs??0),0)/s.queries.length,x=p.has("slow")?"slow":s.repeated?"n1":"",b=l&&s.repeated?s.queries.map(f=>`<tr class="child"><td></td><td><div class="sub">params ${r(ce(f.params,120))}</div></td><td class="rows">${X(f)}</td><td class="dur">${$(f.durationMs)}</td><td></td></tr>`).join(""):"";return`<tr class="${s.repeated||p.has("duplicate")?"warn":""}${l?" open":""}">
        <td class="num">${i+1}</td>
        <td>
          <div class="sql mono ${l?"formatted":"clip"}" data-action="expand" data-id="${r(o.id)}">${l?qe(P(o.sql)):r(o.sql)}${d}</div>
          ${l?"":Ce(t.analysis,o)}
          <div class="meta"><div class="sub">${r(c)}${u?` \xB7 ${u}`:""}${o.error?` \xB7 <span class="badge error">${r(o.error.code??"")}</span> ${r(o.error.message)}`:""}</div>${l?"":`<span class="links">${s.repeated?oe(o):""}${Oe(o)}</span>`}</div>
        </td>
        <td class="rows">${zt(s.queries)}</td>
        <td class="dur">${s.repeated?`${s.queries.length} \xD7 ${$(h)}`:`<b>${$(o.durationMs)}</b>`}<div class="meter ${x}" style="width:${Math.max(4,(s.repeated?h:o.durationMs??0)/n*100)}%"></div></td>
        ${pe(t,Je(e,o))}
      </tr>${l?je(t.analysis,o,s.queries.length,t.root):""}${b}`}).join("")}</tbody></table>`}var X=t=>t.rows!==void 0?`${t.rows.toLocaleString("en-US")}${Xe(t.rows)}`:t.changedRows!==void 0?`${t.changedRows.toLocaleString("en-US")} changed`:"\u2013",Xe=t=>`<span class="unit"> ${t===1?"row":"rows"}</span>`;function zt(t){if(t.length===1)return X(t[0]);let e=new Set(t.map(X));if(e.size===1)return`${t.length} \xD7 ${[...e][0]}`;let n=t.reduce((a,s)=>a+(s.rows??0),0);return`${n.toLocaleString("en-US")}${Xe(n)} in all`}function Dt(t,e){if(!e.operations.length)return'<div class="empty">No EF Core operations in this request.</div>';let n=Math.max(...e.operations.map(s=>s.durationMs??0),1);return`<table><thead><tr><th>#</th><th>Operation \xB7 args</th><th>Duration</th><th>SQL</th><th>Rows</th><th>Origin</th></tr></thead><tbody>${e.operations.map((s,i)=>`<tr>
        <td class="num">${i+1}</td>
        <td><b>${r(J(s))}</b>${s.error?'<span class="badge error">error</span>':""}
          <div class="sub mono">${r(ce(s.args??{},200))}</div>
          ${s.error?`<div class="sub">${r(s.error.message)}</div>`:""}</td>
        <td class="dur"><b>${$(s.durationMs)}</b><div class="meter" style="width:${Math.max(4,(s.durationMs??0)/n*100)}%"></div></td>
        <td>${w(s.queryIds.length,"query","queries")}</td>
        <td class="rows">${Ht(e,s)}</td>
        ${pe(t,s.origin)}
      </tr>`).join("")}</tbody></table>`}function Ht(t,e){let n=t.queries.find(a=>a.id===e.queryIds[0]);return n?X(n):"\u2013"}function Qt(t){let e=[...t.operations.map(d=>d.startMs+(d.durationMs??0)),...t.queries.map(d=>d.startMs+(d.durationMs??0))],n=Math.max(t.durationMs??0,...e,1),a=(d,c,u)=>`<i class="${u}" style="left:${d/n*100}%;width:${(c??0)/n*100}%"></i>`,s=d=>{let c=new Set(t.warnings.filter(u=>u.queryIds.some(h=>d.includes(h))).map(u=>u.kind));return c.has("slow")?"slow":c.has("n+1")?"n1":""},i=[],o=new Map;for(let d of t.operations){let c=`${J(d)}@${d.origin?.[0]?.file}:${d.origin?.[0]?.line}`;o.set(c,[...o.get(c)??[],d])}for(let d of o.values()){let c=`${J(d[0])}${d.length>1?` \xD7${d.length}`:""}`;i.push(`<div class="label" title="${r(c)}">${r(c)}</div><div class="track">${d.map(u=>a(u.startMs,u.durationMs,s(u.queryIds))).join("")}</div>`)}let l=t.queries.filter(d=>!d.opId),m=new Map;for(let d of l)m.set(d.txId??d.fingerprint,[...m.get(d.txId??d.fingerprint)??[],d]);for(let[d,c]of m){let u=c[0].txId===d?`transaction ${d}`:c[0].sql.slice(0,48);i.push(`<div class="label mono" title="${r(c[0].sql)}">${r(u)}</div><div class="track">${c.map(h=>a(h.startMs,h.durationMs,`raw ${s([h.id])}`)).join("")}</div>`)}return`<div class="timeline"><div></div><div class="axis">${[0,.25,.5,.75,1].map(d=>`<span style="left:${d*100}%">${Math.round(n*d)} ms</span>`).join("")}</div>${i.join("")}</div>
    <div class="hint">Operations and the SQL outside them, over the ${$(t.durationMs)} of the ${q(t)?"request":"run"}.</div>`}var Ft={"n+1":t=>`The same statement ran ${t} times: likely an N+1. Load it once with Include() or a single query.`,duplicate:t=>`The same SQL with the same parameters ran ${t} times.`,slow:()=>"This query took 100 ms or more.",truncated:(t,{summary:e})=>e.unrecordedQueries?`${(e.queryCount+e.unrecordedQueries).toLocaleString("en-US")} queries: the first ${e.queryCount.toLocaleString("en-US")} are here, the rest were only counted.`:"More than 1,000 queries: the rest were not recorded."};function Vt(t,e){return e.warnings.length?`<table><thead><tr><th>Kind</th><th>What</th><th>Origin</th></tr></thead><tbody>${e.warnings.map(a=>{let s=e.queries.find(i=>i.id===a.queryIds[0]);return`<tr class="warn">
        <td><span class="badge ${a.kind==="n+1"?"n1":a.kind==="truncated"?"slow":a.kind}">${a.kind==="n+1"?"N+1":a.kind}</span></td>
        <td>${r(Ft[a.kind](a.queryIds.length,e))}${s?`<div class="sub mono sql clip">${r(s.sql)}</div>`:""}${a.kind==="n+1"&&s?`<div class="links">${oe(s)}</div>`:""}</td>
        ${s?pe(t,Je(e,s)):"<td></td>"}
      </tr>`}).join("")}</tbody></table>`:'<div class="empty">No warnings. Nice.</div>'}var Ut={script:{note:"a process that never listened: its whole run",name:"File"},startup:{note:"what the server did before it listened",name:"File"},task:{note:"one run of profileTask()",name:"Task"},background:{note:"queries outside any request, until 200 ms passed with none",name:"Started at"}};function Wt(t,e){let n=`${t.base}/api/profiles/${e.token}`,a=Ut[e.kind];return _e(a?[["Kind",`${e.kind} <span class="sub">(${a.note})</span>`],[a.name,`<span class="mono">${r(e.request.url||"\u2013")}</span>`],["Duration",$(e.durationMs)],["Time in database",`${$(e.summary.dbTimeMs)} <span class="sub">(busy time; queries in parallel count once)</span>`],["Started",new Date(e.startedAt).toLocaleString()],["Token",`<span class="mono">${r(e.token)}</span>`],["JSON",`<a href="${r(n)}" target="_blank" rel="noopener">${r(n)}</a>`]]:[["Method",r(e.request.method)],["URL",`<span class="mono">${r(e.request.url)}</span>`],["Status",`<span class="status tone-${M(e.response?.status)}">${e.response?.status??"\u2026"}</span>`],["Kind",e.kind],["Duration",$(e.durationMs)],["Time in database",`${$(e.summary.dbTimeMs)} <span class="sub">(busy time; queries in parallel count once)</span>`],["Started",new Date(e.startedAt).toLocaleString()],["Framework",r(e.framework.name)],["Token",`<span class="mono">${r(e.token)}</span> <span class="sub">(X-Debug-Token)</span>`],["JSON",`<a href="${r(n)}" target="_blank" rel="noopener">${r(n)}</a>`]])}var _e=t=>`<dl>${t.map(([e,n])=>`<dt>${e}</dt><dd>${n}</dd>`).join("")}</dl>`;function et(t){return t.minimized?Gt(t):[t.open?Jt(t):"",Kt(t),t.showRecent?_t(t):""].join("")}function tt(t){let e=t.page?[t.page,...t.calls]:t.calls;return{requests:e.length,queries:e.reduce((n,a)=>n+a.summary.queryCount,0),dbTimeMs:e.reduce((n,a)=>n+a.summary.dbTimeMs,0),warnings:e.reduce((n,a)=>n+a.warningCount,0),errors:e.reduce((n,a)=>n+a.summary.errorCount,0)}}function Kt(t){let{page:e}=t,n=tt(t),a=e?`${L(e)}
       <span class="url">${r(e.request.url)}</span>
       ${t.calls.length?`<span><b>${t.calls.length}</b> ${t.calls.length===1?"call":"calls"}</span>`:""}
       <span><b>${n.queries}</b> queries</span>
       <span class="db"><b>${$(n.dbTimeMs)}</b> in DB</span>
       ${n.warnings?`<span><i class="dot"></i>${Ye(n.warnings,"warning")}</span>`:""}
       ${n.errors?`<span><i class="dot bad"></i>${Ye(n.errors,"error")}</span>`:""}`:'<span class="url">No profile for this page yet</span>';return`<div class="strip">
    <button class="summary" data-action="toggle" aria-expanded="${t.open}" title="${t.open?"Close":"Open"} the database profiler">${a}</button>
    ${t.pinned?'<button class="chip" data-action="follow">Back to this page</button>':""}
    <button class="chip${t.showRecent?" on":""}" data-action="recent">Recent <span class="paren">(</span>${t.recent.length}<span class="paren">)</span></button>
    ${O(t.theme)}
    <span class="brand">${j}<span class="brand-name">Query Profiler</span></span>
    <button class="chip" data-action="minimize" title="Minimize" aria-label="Minimize">\u25BE</button>
  </div>`}var Ye=(t,e)=>`${t}<span class="word"> ${t===1?e:`${e}s`}</span>`;function Gt(t){let e=tt(t);return`<button class="pill" data-action="restore" title="Open the database profiler">${j}${t.page?`<b>${e.queries}</b> queries \xB7 ${$(e.dbTimeMs)}`:"Query Profiler"}${e.warnings?` \xB7 <i class="dot"></i>${e.warnings}`:""}</button>`}function _t(t){let e=`<div class="recent-head"><b>Recent</b>${t.recent.length?'<button type="button" class="clear" data-action="clear" title="Remove every stored request">Clear</button>':""}</div>`;return t.recent.length?`<div class="recent">${e}${t.recent.map(n=>`<button data-action="pick" data-token="${r(n.token)}" class="${n.token===t.profile?.token?"on":""}">
        ${L(n)} ${r(n.request.url)}
        <div class="sub">${q(n)?`${n.kind} \xB7 `:""}${w(n.summary.queryCount,"query","queries")} \xB7 ${$(n.summary.dbTimeMs)}${n.warningCount?` \xB7 ${w(n.warningCount,"warning")}`:""}</div>
      </button>`).join("")}</div>`:`<div class="recent">${e}<div class="empty">No requests yet</div></div>`}var Bt=[["requests","Requests"],["queries","Queries"],["operations","Operations"],["timeline","Timeline"],["warnings","Warnings"],["request","Request"]];function Jt(t){let{profile:e}=t,n={...t.page?{requests:1+t.calls.length}:{},...e?{queries:e.queries.length,operations:e.operations.length,warnings:e.warnings.length}:{}},a=Bt.map(([i,o])=>`<button class="tab${t.tab===i?" on":""}" data-action="tab" data-tab="${i}">${e?Z(e,i,o):o}${n[i]===void 0?"":` (${n[i]})`}</button>`).join(""),s=e?`<a href="${r(`${t.base}/${e.token}`)}" target="_blank" rel="noopener">Open full profile</a>`:"";return`<div class="panel" style="height:${t.height}px">
    <div class="handle" data-drag title="Drag to resize"></div>
    <div class="tabs">${a}<span class="spacer"></span>${s}${O(t.theme)}</div>
    <div class="body">${t.tab==="requests"?nt(t):e?Xt(t,e):'<div class="empty">Open a page or run a request to see what the database did.</div>'}</div>
  </div>`}function Ze(t,e,n){let a=e.token===t.profile?.token,s=n!=="page",i=s?`<span class="branch${n==="last call"?" last":""}"><i></i></span>`:"";return`<tr class="${s?"child":"main"}${a?" on":""}" data-action="select" data-token="${r(e.token)}">
    <td>${i}${L(e)}</td>
    <td><span class="mono">${r(e.request.url)}</span><div class="sub">${e.kind}${e.warningCount?` \xB7 <i class="dot"></i>${w(e.warningCount,"warning")}`:""}</div></td>
    <td>${w(e.summary.queryCount,"query","queries")}</td>
    <td class="dur">${$(e.summary.dbTimeMs)}<div class="sub">${$(e.durationMs)} total</div></td>
  </tr>`}function nt(t){return t.page?`<table class="requests"><thead><tr><th>Request</th><th>URL</th><th>Queries</th><th>In DB</th></tr></thead><tbody>${[Ze(t,t.page,"page"),...t.calls.map((n,a)=>Ze(t,n,a===t.calls.length-1?"last call":"call"))].join("")}</tbody></table>
    <div class="hint">The page and the calls it made. Pick one to see its queries.</div>`:'<div class="empty">No profile for this page yet.</div>'}function Xt(t,e){return t.tab==="requests"?nt(t):Y(t,e,t.tab)}var rt="ef-query-profiler:ui",lt=20,at=lt+20,he=t=>t.filter(e=>e.kind!=="background").slice(0,lt),ee=class extends HTMLElement{#n=this.attachShadow({mode:"open"});#l;#t;#d=[];#p=!1;#a;#r;#e={base:"/_profiler",root:"",editor:"vscode",calls:[],recent:[],open:!1,minimized:!1,showRecent:!1,pinned:!1,tab:"requests",height:Math.round(window.innerHeight*.4),expanded:new Set,analysis:N(),theme:"dark"};connectedCallback(){this.#e.base=this.dataset.base??this.#e.base,this.#e.editor=this.dataset.editor??this.#e.editor,Object.assign(this.#e,Zt()),this.#e.theme=G(this),this.dataset.theme=this.#e.theme,this.#n.addEventListener("click",this.#$),this.#n.addEventListener("pointerdown",this.#v),this.#h()}disconnectedCallback(){this.#l?.(),this.#a?.listeners.delete(this.#b)}async#h(){let{base:e}=this.#e,[n,a]=await Promise.all([k(`${e}/api/meta`),k(`${e}/api/profiles?limit=${at}`)]);if(!n)return;this.#e.root=n.root??"",this.#p=n.analysis===!0,this.#e.recent=he(a??[]),this.#l=W(`${e}/api/stream`,{onProfile:o=>this.#m(o),onResume:()=>{this.#c()},onClear:()=>this.#s()}),this.#a=Ge(e),this.#a.listeners.add(this.#b),Yt(()=>{this.#r=location.pathname,this.#g()});let s=location.pathname+location.search,i=this.dataset.token??this.#e.recent.find(o=>o.kind==="document"&&o.request.url===s)?.token;i?await this.#o(i,!0):this.#i()}async#o(e,n){n&&this.#x(e),this.#e.pinned=!n;let[a,s]=await Promise.all([this.#f(e),k(`${this.#e.base}/api/profiles?parent=${e}`)]);this.#e.page=a,this.#e.calls=(s??[]).reverse(),await this.#u(e)}async#f(e){let n=this.#e.recent.find(m=>m.token===e);if(n)return n;let a=await k(`${this.#e.base}/api/profiles/${e}`);if(!a)return;let{operations:s,queries:i,warnings:o,...l}=a;return{...l,warningCount:o.length}}async#u(e){let n=await k(`${this.#e.base}/api/profiles/${e}`);if(n){this.#e.profile=n,this.#e.expanded=new Set;let a=N();this.#e.analysis=a,this.#p&&U(this.#e.base,n.token).then(s=>{a.findings=s,this.#i()})}this.#i()}#m(e){let n=this.#e;n.recent=he(K([e],n.recent)),e.token===n.page?.token&&(n.page=e),n.page&&e.parentToken===n.page.token&&(n.calls=[...n.calls.filter(a=>a.token!==e.token),e]),this.#i()}async#c(){let{base:e,page:n}=this.#e,[a,s]=await Promise.all([k(`${e}/api/profiles?limit=${at}`),n&&k(`${e}/api/profiles?parent=${n.token}`)]),i=this.#e;i.recent=he(a??[]),s&&n?.token===i.page?.token&&(i.calls=s.reverse()),this.#i()}#s(){this.#e.recent=[],this.#e.calls=[],this.#i()}#g(){let e=this.#r,n=e&&[...this.#d].reverse().find(a=>a.path===e);n&&(this.#r=void 0,this.#d=[],this.#e.pinned?this.#x(n.token):this.#o(n.token,!0))}#b=e=>{this.#d.push(e),this.#g()};#x(e){this.#t=e,this.#a&&(this.#a.page=e)}#$=e=>{let n=e.target.closest("[data-action]");if(!n||n.tagName==="A")return;e.stopPropagation();let a=this.#e,s={base:a.base,token:a.profile?.token,expand:(i,o)=>{let l=new Set(a.expanded);o?l.add(i):l.delete(i),a.expanded=l},toQueries:()=>a.tab="queries"};if(!V(n,a.analysis,s,()=>this.#i())){switch(n.dataset.action){case"toggle":a.open=!a.open,a.showRecent=!1;break;case"tab":a.tab=n.dataset.tab;break;case"theme":{let i=B(n);i&&(_(this,i),a.theme=i);break}case"minimize":a.minimized=!0,a.open=!1,a.showRecent=!1;break;case"restore":a.minimized=!1;break;case"recent":a.showRecent=!a.showRecent;break;case"clear":Q(a.base).then(i=>i&&this.#s());return;case"select":a.tab="queries",this.#u(n.dataset.token);return;case"pick":{let i=a.recent.find(o=>o.token===n.dataset.token);if(a.showRecent=!1,a.open=!0,i){let o=i.parentToken??i.token;this.#o(o,o===this.#t)}return}case"follow":this.#t&&this.#o(this.#t,!0);return;case"expand":{let i=n.dataset.id,o=new Set(a.expanded);o.delete(i)||o.add(i),a.expanded=o;break}case"copy":{let i=a.profile?.queries.find(o=>o.id===n.dataset.id);i&&navigator.clipboard.writeText(P(H(i))).then(()=>n.textContent="Copied");return}}ot(a),this.#i()}};#v=e=>{if(!e.target.closest("[data-drag]"))return;e.preventDefault();let a=i=>{let o=window.innerHeight-i.clientY-34;this.#e.height=Math.min(Math.max(o,120),window.innerHeight-34-40);let l=this.#n.querySelector(".panel");l&&(l.style.height=`${this.#e.height}px`)},s=()=>{window.removeEventListener("pointermove",a),window.removeEventListener("pointerup",s),ot(this.#e)};window.addEventListener("pointermove",a),window.addEventListener("pointerup",s)};#i(){let e=this.#n.querySelector(".body")?.scrollTop??0;this.#n.innerHTML=`<style>${le}</style>${et(this.#e)}`;let n=this.#n.querySelector(".body");n&&(n.scrollTop=e)}},it="ef-query-profiler:navigated";function Yt(t){let e=window.history;if(addEventListener("popstate",t),addEventListener(it,t),!e.queryProfiler){e.queryProfiler=!0;for(let n of["pushState","replaceState"]){let a=e[n].bind(e);e[n]=(...s)=>{a(...s),dispatchEvent(new Event(it))}}}}function Zt(){try{return JSON.parse(localStorage.getItem(rt)??"{}")}catch{return{}}}function ot({open:t,minimized:e,tab:n,height:a}){try{localStorage.setItem(rt,JSON.stringify({open:t,minimized:e,tab:n,height:a}))}catch{}}var ge=()=>({open:new Set}),en=6;function dt(t,e,n){let a=Object.values(n).reduce((c,u)=>c+(u??0),0),{state:s}=t,i=s!==void 0&&"loading"in s,m=`<div class="session-head"><h2>Analysis of the session</h2>${a?`<button class="analyze" data-action="session-analyze"${i?" disabled":""}>${i?"Analyzing\u2026":s?"Analyze again \u203A":"Analyze the session \u203A"}</button>`:""}</div>`,p=c=>`<section class="session">${m}<div class="lead">${c}</div></section>`;if(!a)return p("Nothing to analyze yet. Open a page of your app.");if(!s)return p(`Asks your database for the plan of every distinct statement in the last ${I(n)} (the same SQL with other values counts once), and adds up which indexes and fixes save the most time. Nothing is run.`);if("loading"in s)return p("Asking the database about each statement\u2026");if("error"in s)return p(`Couldn't analyze the session: ${r(s.error)}`);let{session:d}=s;return d.shapes?`<section class="session">${m}<div class="lead">${tn(t,d)}</div>${nn(t,d)}
    ${sn(t,e,d)}
    ${on(t,e,d.rules)}
    ${rn(d.tables)}
    ${ln(d)}</section>`:p(`No statement in the last ${I(d.kinds)} is one the database can be asked about.`)}function tn(t,e){let n=w(e.shapes,"distinct statement"),a=e.analyzed===e.shapes?n:`${e.analyzed} of ${n}`,s=e.databases.length?e.databases.map(l=>`<b>${C[l.engine]} ${r(l.version)}</b>`).join(", "):"the database",i=e.skipped?` ${w(e.skipped,"statement")} could not be asked: ${e.skipped===1?"its":"their"} connection is gone, or is not one the profiler can ask.`:"",o=e.failed.length?` The database could not plan ${w(e.failed.length,"statement")}. ${z(t,"failed","Show why","Hide")}`:"";return`${a} in ${I(e.kinds)}, each planned by ${s} once, through its slowest run. Nothing was run.${i}${o}`}function nn(t,e){return t.open.has("failed")?e.failed.map(n=>`<div class="shape"><div class="sql mono clip">${r(n.sql)}</div><span class="sub">${r(n.message)}</span></div>`).join(""):""}function sn(t,e,n){if(!n.indexes.length)return'<h3>Indexes to add</h3><div class="lead">None: no index would help the statements it planned.</div>';let a=Math.max(...n.indexes.map(i=>i.totalMs),.01);return`<h3>Indexes to add</h3><table><thead><tr><th>Index</th><th>Fixes</th><th>Runs</th><th>Time</th><th>Where</th></tr></thead><tbody>${n.indexes.map(i=>`<tr>
        <td>${an(t,e,i)}</td>
        <td class="n">${w(i.shapes.length,"query","queries")}</td>
        <td class="n">${i.runs}</td>
        <td class="dur">${$(i.totalMs)}${be(i.totalMs,a)}</td>
        <td class="routes mono">${i.routes.map(r).join(" \xB7 ")}</td>
      </tr>`).join("")}</tbody></table>`}function an(t,e,n){let a=n.prisma??n.sql??n.name,s=`sql:${n.name}`,i=`queries:${n.name}`,[o]=n.shapes,l=[me(a),n.prisma&&n.sql?z(t,s,"Show SQL","Hide SQL"):"",n.shapes.length===1&&o?fe(e,o.example,"Open the query \u203A"):z(t,i,`Show the ${n.shapes.length} queries`,"Hide the queries")].join(""),m=n.covers.length?`<div class="sub">Also serves the queries ${n.covers.map(c=>`<span class="mono">${r(c)}</span>`).join(", ")} was suggested for.</div>`:"",p=n.prisma&&n.sql&&t.open.has(s)?`<div class="line"><span class="mono">${r(n.sql)}</span>${me(n.sql)}</div>`:"",d=t.open.has(i)?n.shapes.map(c=>`<div class="shape"><div class="sql mono clip">${r(c.sql)}</div><span class="sub">${w(c.runs,"run")} \xB7 ${$(c.totalMs)}</span>${fe(e,c.example,"Open")}</div>`).join(""):"";return`<span class="mono">${r(a)}</span><span class="on-table">on ${r(n.table)}</span><div class="acts">${l}</div>${m}${p}${d}`}function on(t,e,n){if(!n.length)return'<h3>What the rules find</h3><div class="lead">Nothing to fix in how they read.</div>';let a=0,s=n.filter(u=>u.severity==="problem"||u.severity==="warning"&&++a<=en),i=n.filter(u=>!s.includes(u)),o=t.open.has("rules"),l=Math.max(...n.map(u=>u.totalMs),.01),m=(o?[...s,...i]:s).map(u=>`<tr>
        <td class="n"><span class="badge ${u.severity}">${u.severity}</span></td>
        <td>${r(u.message)}</td>
        <td class="n">${u.shapes}</td>
        <td class="n">${u.runs}</td>
        <td class="dur">${$(u.totalMs)}${be(u.totalMs,l)}</td>
        <td class="n">${fe(e,u.example,"Open")}</td>
      </tr>`).join(""),p=i.filter(u=>u.severity==="warning").length,d=i.length-p,c=i.length?`<div class="fold">${z(t,"rules","\u25B8","\u25BE")} <b>${[p?w(p,"more warning"):"",d?w(d,"info finding"):""].filter(Boolean).join(" and ")}</b> ${z(t,"rules","Show","Hide")}</div>`:"";return`<h3>What the rules find</h3><table><thead><tr><th></th><th>Finding</th><th>Queries</th><th>Runs</th><th>Time</th><th></th></tr></thead><tbody>${m}</tbody></table>${c}`}function rn(t){if(!t.length)return"";let e=Math.max(...t.map(a=>a.totalMs),.01);return`<h3>Tables</h3><table><thead><tr><th>Table</th><th>Queries</th><th>Runs</th><th>Time</th><th>Read in full</th></tr></thead><tbody>${t.map(a=>`<tr>
        <td><b>${r(a.table)}</b></td>
        <td class="n">${a.shapes}</td>
        <td class="n">${a.runs}</td>
        <td class="dur">${$(a.totalMs)}${be(a.totalMs,e)}</td>
        <td class="n">${a.fullReads?`${a.fullReads} of ${w(a.shapes,"query","queries")}`:"\u2013"}</td>
      </tr>`).join("")}</tbody></table>`}function ln(t){if(!t.notes.length)return"";let[e]=t.databases,n=t.databases.length===1&&e?`${C[e.engine]} manual`:"Manual";return`<div class="h">About the tables, whatever the query</div>${t.notes.map(a=>dn(a,n)).join("")}`}function dn(t,e){let n=t.fix?.prisma??t.fix?.sql,a=t.fix?`<span class="fix">${r(t.fix.text)}</span>${n?`<div class="line"><span class="mono">${r(n)}</span>${me(n)}</div>`:""}`:"",s=t.docs?`<a class="docs" href="${r(t.docs)}" target="_blank" rel="noopener">${e}</a>`:"<span></span>";return`<div class="find"><span><span class="badge ${t.severity}">${t.severity}</span></span><div class="what"><span class="msg">${r(t.message)}</span>${a}</div>${s}</div>`}var be=(t,e)=>`<div class="meter" style="width:${Math.max(2,t/e*100)}%"></div>`,z=(t,e,n,a)=>`<button class="link" data-action="session-section" data-key="${r(e)}">${t.open.has(e)?a:n}</button>`,fe=(t,{token:e,queryId:n},a)=>`<a class="link" href="${r(`${t}/${e}#${n}`)}" data-action="go">${a}</a>`,me=t=>`<button class="link" data-action="copy-text" data-copy="${r(t)}">Copy</button>`;function ct(t,e,n,a){switch(t.dataset.action){case"session-analyze":return e.state&&"loading"in e.state||(e.state={loading:!0},a(),A(`${n}/api/stats/analysis`).then(s=>{e.state="error"in s?s:{session:s.body},e.open=new Set,a()})),!0;case"session-section":{let s=t.dataset.key,i=new Set(e.open);return i.delete(s)||i.add(s),e.open=i,a(),!0}default:return!1}}var cn=[["queries","Queries"],["operations","Operations"],["timeline","Timeline"],["warnings","Warnings"],["request","Request"]];function ut(t){return`<div class="app">
    <aside class="side">
      <div class="brand-row">${j}Query Profiler<span class="spacer"></span>${O(t.theme)}</div>
      <nav class="switch">
        <a href="${r(t.base)}" data-action="go" class="${t.view==="requests"?"on":""}">Requests</a>
        <a href="${r(`${t.base}/stats`)}" data-action="go" class="${t.view==="stats"?"on":""}">Stats</a>
        <button type="button" class="clear" data-action="clear" title="Remove every stored request">Clear</button>
      </nav>
      <input class="filter" type="search" placeholder="Filter by path or status" aria-label="Filter requests" value="${r(t.filter)}">
      <nav class="list">${xe(t)}</nav>
    </aside>
    <main class="main page">${t.view==="stats"?hn(t):t.profile?un(t,t.profile):'<div class="empty">No requests yet. Open a page of your app.</div>'}</main>
  </div>`}function pn(t,e){let n=new Set(t.map(o=>o.token)),a=t.filter(o=>!o.parentToken||!n.has(o.parentToken)),s=e.trim().toLowerCase(),i=o=>!s||o.request.url.toLowerCase().includes(s)||String(o.response?.status??"").startsWith(s);return a.map(o=>[o,t.filter(l=>l.parentToken===o.token).reverse()]).filter(([o,l])=>i(o)||l.some(i))}function xe(t){let e=pn(t.list,t.filter);if(!e.length)return'<div class="empty">Nothing matches.</div>';let n=(s,i)=>{let o=s.token===t.profile?.token&&t.view==="requests";return`<a href="${r(`${t.base}/${s.token}`)}" data-action="go" class="item${i?" child":""}${o?" on":""}">
      ${i?'<i class="node"></i>':""}${L(s)} <span class="mono">${r(s.request.url)}</span>
      <div class="sub">${q(s)?`${s.kind} \xB7 `:""}${w(s.summary.queryCount,"query","queries")} \xB7 ${$(s.summary.dbTimeMs)}${s.warningCount?` \xB7 <i class="dot"></i>${w(s.warningCount,"warning")}`:""}</div>
    </a>`},a=s=>s.length?`<ul class="calls-tree">${s.map(i=>`<li>${n(i,!0)}</li>`).join("")}</ul>`:"";return e.map(([s,i])=>`<div class="group">${n(s,!1)}${a(i)}</div>`).join("")}function un(t,e){let n=t.list.find(p=>p.token===e.parentToken),a=t.list.filter(p=>p.parentToken===e.token).reverse(),s=new Date(e.startedAt).toLocaleTimeString(),i={queries:e.queries.length,operations:e.operations.length,warnings:e.warnings.length},o=cn.map(([p,d])=>`<button class="tab${t.tab===p?" on":""}" data-action="tab" data-tab="${p}">${Z(e,p,d)}${i[p]===void 0?"":` (${i[p]})`}</button>`).join(""),l=q(e)?`${r(e.request.method)} ${r(e.request.url)} \xB7 <span class="status tone-${M(e.response?.status)}">${e.response?.status??"\u2026"}</span>`:`${e.kind} ${r(e.request.url)}`,m=q(e)?e.kind:"outside any request";return`<header class="head">
      <div>
        <h1>${l} \xB7 ${$(e.durationMs)}</h1>
        <div class="sub">token <span class="mono">${r(e.token)}</span> \xB7 ${r(s)} \xB7 ${m}${n?` \xB7 called from <a href="${r(`${t.base}/${n.token}`)}" data-action="go">${r(n.request.url)}</a>`:""}</div>
      </div>
      <a class="button" href="${r(`${t.base}/api/profiles/${e.token}`)}" download="ef-query-profiler-${r(e.token)}.json">Download JSON</a>
    </header>
    <div class="cards">
      <div class="card"><b>${e.summary.queryCount}</b>queries</div>
      <div class="card"><b>${$(e.summary.dbTimeMs)}</b>in the database</div>
      <div class="card"><b>${e.summary.operationCount}</b>operations</div>
      <div class="card${e.warnings.length?" warn":""}"><b>${e.warnings.length}</b>${e.warnings.length?`warnings: ${r([...new Set(e.warnings.map(p=>p.kind==="n+1"?"N+1":p.kind))].join(", "))}`:"warnings"}</div>
    </div>
    ${a.length?`<h2>Calls from this page</h2><div class="calls">${a.map(p=>`<a href="${r(`${t.base}/${p.token}`)}" data-action="go">${r(p.request.method)} ${r(p.request.url)} \xB7 ${w(p.summary.queryCount,"query","queries")}</a>`).join("")}</div>`:""}
    <div class="tabs">${o}</div>
    <div class="content">${Y(t,e,t.tab)}</div>`}function pt(t,e){return e.length?`<table><thead><tr><th>SQL</th><th>Runs</th><th>Slowest</th><th>Total</th><th></th></tr></thead><tbody>${e.map(n=>`<tr>
        <td><div class="sql mono clip">${r(n.sql)}</div></td>
        <td>${n.count}</td>
        <td class="dur">${$(n.maxMs)}</td>
        <td class="dur">${$(n.totalMs)}</td>
        <td class="origin"><a href="${r(`${t.base}/${n.token}`)}" data-action="go">profile</a></td>
      </tr>`).join("")}</tbody></table>`:'<div class="empty">No queries yet.</div>'}function hn(t){let{stats:e}=t;return e?`<header class="head"><div><h1>Stats</h1><div class="sub">Across the last ${I(e.kinds)}.</div></div></header>
    ${t.analyzes?dt(t.session,t.base,e.kinds):""}
    <h2>Slowest statements</h2>${pt(t,e.slowest)}
    <h2>Most repeated statements</h2>${pt(t,e.repeated)}
    ${e.models.length?`<h2>By model</h2><table><thead><tr><th>Model</th><th>Operations</th><th>Time</th></tr></thead><tbody>${e.models.map(n=>`<tr><td><b>${r(n.model)}</b></td><td>${n.operations}</td><td class="dur">${$(n.totalMs)}</td></tr>`).join("")}</tbody></table>`:""}
    <h2>By route</h2><table><thead><tr><th>Path</th><th>Requests</th><th>Queries</th><th>In the database</th><th>Warnings</th></tr></thead><tbody>${e.routes.map(n=>`<tr><td class="mono">${r(n.path)}</td><td>${n.requests}</td><td>${n.queries}</td><td class="dur">${$(n.dbTimeMs)}</td><td>${n.warnings}</td></tr>`).join("")}</tbody></table>`:'<div class="empty">Loading\u2026</div>'}var $e=100,fn=t=>{let e=t.filter(n=>!n.parentToken);return e.find(n=>n.kind!=="background")??e[0]},te=class extends HTMLElement{#n=this.attachShadow({mode:"open"});#l;#t={base:"/_profiler",root:"",editor:"vscode",expanded:new Set,analysis:N(),session:ge(),list:[],filter:"",view:"requests",tab:"queries",theme:"dark",analyzes:!1};connectedCallback(){this.#t.base=this.dataset.base??this.#t.base,this.#t.editor=this.dataset.editor??this.#t.editor,this.#t.theme=G(this),this.dataset.theme=this.#t.theme,this.#n.addEventListener("click",this.#u),this.#n.addEventListener("input",this.#m),addEventListener("popstate",this.#r),this.#d()}disconnectedCallback(){this.#l?.(),removeEventListener("popstate",this.#r)}async#d(){let{base:e}=this.#t,[n,a]=await Promise.all([k(`${e}/api/meta`),k(`${e}/api/profiles?limit=${$e}`)]);this.#t.root=n?.root??"",this.#t.analyzes=n?.analysis===!0,this.#t.list=a??[],this.#l=W(`${e}/api/stream`,{onProfile:s=>this.#p([s]),onResume:()=>{k(`${e}/api/profiles?limit=${$e}`).then(s=>{this.#t.list=s??[],this.#c()})},onClear:()=>this.#a()}),await this.#e()}#p(e){this.#t.list=K(e,this.#t.list,$e),this.#c()}#a(){let e=this.#t;e.list=[],e.profile=void 0,e.session=ge(),e.view==="stats"?this.#e():(history.replaceState(null,"",e.base),this.#s())}#r=()=>{this.#e()};async#e(){let e=this.#t,n=location.pathname.slice(e.base.length).replace(/^\//,"");if(e.view=n==="stats"?"stats":"requests",e.view==="stats")e.stats=await k(`${e.base}/api/stats`);else{let s=/^[0-9a-f]{6}$/.test(n)?n:fn(e.list)?.token;e.profile=s?await k(`${e.base}/api/profiles/${s}`):void 0,e.expanded=new Set;let i=N();e.analysis=i,e.profile&&e.analyzes&&U(e.base,e.profile.token).then(o=>{i.findings=o,this.#s()})}let a=e.view==="requests"&&e.profile&&this.#h(e.profile);this.#s(),a&&this.#n.querySelector(`[data-action="expand"][data-id="${a}"]`)?.scrollIntoView({block:"center"})}#h(e){let n=/^#(q_\d+)$/.exec(location.hash)?.[1],a=n&&ue(e).find(i=>i.queries.some(o=>o.id===n)),s=a?a.queries[0]?.id:void 0;if(s)return this.#t.tab="queries",re(this.#t.analysis,this.#o(),s,()=>this.#s()),s}#o(){let e=this.#t;return{base:e.base,token:e.profile?.token,expand:(n,a)=>{let s=new Set(e.expanded);a?s.add(n):s.delete(n),e.expanded=s},toQueries:()=>e.tab="queries"}}#f(e){history.pushState(null,"",e),this.#e()}#u=e=>{let n=e.target.closest("[data-action]");if(!n)return;let a=this.#t;if(!V(n,a.analysis,this.#o(),()=>this.#s())&&!ct(n,a.session,a.base,()=>this.#s())){switch(n.dataset.action){case"go":{let s=e;if(s.metaKey||s.ctrlKey||s.shiftKey||s.button!==0)return;e.preventDefault(),this.#f(n.getAttribute("href"));return}case"tab":a.tab=n.dataset.tab;break;case"clear":Q(a.base).then(s=>s&&this.#a());return;case"theme":{let s=B(n);s&&(_(this,s),a.theme=s);break}case"expand":{let s=n.dataset.id,i=new Set(a.expanded);i.delete(s)||i.add(s),a.expanded=i;break}case"copy":{let s=a.profile?.queries.find(i=>i.id===n.dataset.id);s&&navigator.clipboard.writeText(P(H(s))).then(()=>n.textContent="Copied");return}default:return}this.#s()}};#m=e=>{let n=e.target;n.classList.contains("filter")&&(this.#t.filter=n.value,this.#c())};#c(){let e=this.#n.querySelector(".list");e&&(e.innerHTML=xe(this.#t))}#s(){this.#n.innerHTML=`<style>${Ue}</style>${ut(this.#t)}`}};var ht="query-profiler-toolbar",ft="query-profiler-page";customElements.get(ht)||customElements.define(ht,ee);customElements.get(ft)||customElements.define(ft,te);export{ft as PAGE_TAG,te as ProfilerPage,ee as ProfilerToolbar,ht as TAG};
