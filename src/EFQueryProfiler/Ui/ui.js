var $t={"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"},r=t=>String(t).replace(/[&<>"']/g,e=>$t[e]),$=t=>t===void 0?"\u2013":`${t>=100?Math.round(t):t.toFixed(1)} ms`;function H(t,e){let n=e.endsWith("/")?e:`${e}/`;return t.startsWith(n)?t.slice(n.length):t}function Te(t,e,n){let a=t.file.split("/");if(e==="none"||!n||/^([a-z]:|\/|\\)/i.test(t.file)||a.some(i=>i===".."||i===""))return;let s=`${n.replace(/\\/g,"/").replace(/\/$/,"")}/${t.file}`;return`${e}://file${s.startsWith("/")?"":"/"}${encodeURI(s)}:${t.line}:${t.column??1}`}function F(t){if(/\$\d+/.test(t.sql))return t.sql.replace(/\$(\d+)/g,(n,a)=>{let s=Number(a)-1;return s<t.params.length?Se(t.params[s]):n});let e=0;return t.sql.replace(/('(?:[^']|'')*')|\?/g,(n,a)=>a??(e<t.params.length?Se(t.params[e++]):n))}function Se(t){return t==null?"NULL":typeof t=="number"||typeof t=="boolean"?String(t):`'${(typeof t=="string"?t:JSON.stringify(t)).replaceAll("'","''")}'`}var M=t=>t===void 0?"muted":t>=500?"bad":t>=400?"warn":"ok",vt=new Set(["script","startup","task","background"]),E=t=>!vt.has(t.kind),Q=t=>t==="task"||t==="script"?"tasks":t==="startup"||t==="background"?"between":"requests",C=t=>t.response?.status??(t.outcome===void 0?"\u2026":t.outcome==="completed"?"":t.outcome),L=t=>E(t)?`<span class="status tone-${M(t.response?.status)}">${`${r(t.request.method)} ${C(t)}`.trim()}</span>`:`<span class="status tone-muted">${t.kind}</span>`;var ae=/(\s+)|('(?:[^']|'')*'?)|("(?:[^"]|"")*"?|`(?:[^`]|``)*`?)|(--[^\n]*|\/\*[\s\S]*?(?:\*\/|$))|(\$\d+|\?)|([A-Za-z_][\w$]*)|(\()|(\))|(,)|([^\s'"`(),A-Za-z_$?]+|\$)/g,ie=["string","name","comment","param","word","open","close","comma"];function qe(t){let e=[],n=!1;for(let a of t.matchAll(ae)){if(a[1]){n=!0;continue}let s=ie.find((o,l)=>a[l+2]!==void 0)??"other",i=a[0];e.push({kind:s,text:i,upper:s==="word"?i.toUpperCase():i,spaced:n}),n=!1}return e}function Ee(t){let e=new Map,n=[];return t.forEach((a,s)=>{a.kind==="open"?n.push(s):a.kind==="close"&&n.length&&e.set(n.pop(),s)}),e}var Re=50,wt="  ",yt=/\$[A-Za-z_]*\$/,kt=new Set(["SELECT","RETURNING","SET","GROUP BY","ORDER BY"]),St=new Set(["WHERE","HAVING"]),Le=new Set(["NATURAL","LEFT","RIGHT","FULL","INNER","CROSS","OUTER"]),Tt=new Set(`SELECT FROM WHERE AND OR NOT IN IS NULL AS ON JOIN LEFT RIGHT INNER OUTER FULL CROSS NATURAL
  LATERAL GROUP ORDER BY HAVING LIMIT OFFSET FETCH INSERT INTO VALUES UPDATE SET DELETE RETURNING
  UNION INTERSECT EXCEPT ALL DISTINCT CASE WHEN THEN ELSE END EXISTS BETWEEN LIKE ILIKE ASC DESC
  NULLS FIRST LAST WITH TRUE FALSE CONFLICT DO NOTHING BEGIN COMMIT ROLLBACK SAVEPOINT RELEASE FOR
  SHARE ANY`.split(/\s+/));function P(t){let e=qe(t);if(e.some(h=>h.kind==="comment"&&h.text.startsWith("--"))||yt.test(t))return t.trim();let a=Ee(e),s=h=>e[h]?.upper??"",i=h=>wt.repeat(h),o=h=>(a.get(h)??h)+1,l=h=>{let x=s(h),b=s(h-1),f=s(h+1);if(e[h]?.kind!=="word")return 0;switch(x){case"SELECT":case"WHERE":case"HAVING":case"LIMIT":case"OFFSET":case"FETCH":case"VALUES":case"RETURNING":case"WITH":case"SET":return 1;case"FROM":return b==="DELETE"||b==="DISTINCT"&&["IS","NOT"].includes(s(h-2))?0:1;case"GROUP":case"ORDER":return f==="BY"?2:0;case"UPDATE":return b==="DO"||b==="FOR"?0:1;case"DELETE":return f==="FROM"?2:1;case"INSERT":return f==="INTO"?2:1;case"UNION":case"INTERSECT":case"EXCEPT":return f==="ALL"||f==="DISTINCT"?2:1;case"ON":return f==="CONFLICT"?2:0;default:{if(x!=="JOIN"&&!Le.has(x))return 0;let g=h;for(;Le.has(s(g));)g+=1;return s(g)==="JOIN"?g-h+1:0}}},p=({from:h,to:x},b)=>{let f="";for(let g=h;g<x;g+=1){let v=e[g],y=f&&v.spaced?" ":"",T=a.get(g);v.kind==="open"&&T!==void 0&&["SELECT","WITH"].includes(s(g+1))?(f+=`${y}(
${c({from:g+1,to:T},b+1)}
${i(b)})`,g=T):f+=y+v.text}return f},m=({from:h,to:x},b)=>{let f=[],g=h;for(let v=h;v<x;v=o(v))v>g&&b(v)&&(f.push({from:g,to:v}),g=v);return f.push({from:g,to:x}),f},d=(h,x,b)=>{let f=x.from;h==="SELECT"&&s(f)==="DISTINCT"&&(f+=1,s(f)==="ON"&&e[f+1]?.kind==="open"&&(f=o(f+1)),h=p({from:x.from-1,to:f},b));let g=m({from:f,to:x.to},y=>e[y-1]?.kind==="comma").map(y=>p(y,b+1)).map(y=>y.replace(/,$/,"")),v=`${h} ${g.join(", ")}`;return g.length<2||!v.includes(`
`)&&i(b).length+v.length<=Re?i(b)+v:`${i(b)}${h}
${g.map(y=>i(b+1)+y).join(`,
`)}`},u=(h,x,b)=>{let f=`${h} ${p(x,b)}`,g=e[x.from]?.kind==="open"&&a.get(x.from)===x.to-1,v=g?{from:x.from+1,to:x.to-1}:x,y=!1,T=m(v,k=>{let R=s(k);return R==="BETWEEN"&&(y=!0),R!=="AND"&&R!=="OR"?!1:R==="AND"&&y?y=!1:!0});if(T.length<2||!f.includes(`
`)&&i(b).length+f.length<=Re)return i(b)+f;let q=T.map(k=>i(b+1)+p(k,b+1));return g?`${i(b)}${h} (
${q.join(`
`)}
${i(b)})`:`${i(b)}${h} ${q.join(`
`).trimStart()}`};function c({from:h,to:x},b){let f=[];for(let g=h;g<x;g=o(g)){let v=l(g);v&&(f.push(g),g+=v-1)}return f[0]!==h&&f.unshift(h),f.map((g,v)=>{let y=f[v+1]??x,T=l(g),q=e.slice(g,g+T).map(xt=>xt.text).join(" "),k={from:g+T,to:y},R=q.toUpperCase();return kt.has(R)&&k.from<k.to?d(q,k,b):St.has(R)&&k.from<k.to?u(q,k,b):i(b)+[q,p(k,b)].filter(Boolean).join(" ")}).join(`
`)}return c({from:0,to:e.length},0)}function Pe(t){let e="";for(let n of t.matchAll(ae)){let a=r(n[0]),s=n[1]?void 0:ie.find((i,o)=>n[o+2]!==void 0);s==="word"&&Tt.has(n[0].toUpperCase())?e+=`<span class="kw">${a}</span>`:s==="string"?e+=`<span class="str">${a}</span>`:s==="param"?e+=`<span class="param">${a}</span>`:s==="comment"?e+=`<span class="cm">${a}</span>`:e+=a}return e}var w=(t,e,n=`${e}s`)=>`${t} ${t===1?e:n}`,Ie=[["script","script"],["task","task"],["startup","startup"],["background","background run"]];function I(t){let e=new Set(Ie.map(([s])=>s)),n=Object.entries(t).filter(([s])=>!e.has(s)).reduce((s,[,i])=>s+(i??0),0),a=[...n?[w(n,"request")]:[],...Ie.flatMap(([s,i])=>t[s]?[w(t[s],i)]:[])];return a.length<=1?a[0]??w(0,"request"):`${a.slice(0,-1).join(", ")} and ${a.at(-1)}`}var Ae="X-Query-Profiler";async function U(t){try{return(await fetch(`${t}/api/profiles`,{method:"DELETE",headers:{[Ae]:"1"}})).ok}catch{return!1}}async function S(t){try{let e=await fetch(t,{headers:{Accept:"application/json"}});return e.ok?await e.json():void 0}catch{return}}async function A(t,e={}){try{let n=await fetch(t,{...e,headers:{Accept:"application/json","Content-Type":"application/json",[Ae]:"1"}}),a=await n.json().catch(()=>({}));return n.ok?{body:a}:{error:a.message??`the profiler answered ${n.status} (${a.error??"error"})`}}catch{return{error:"the profiler could not be reached."}}}var N=()=>({findings:{},estimates:{},measures:{},tabs:{},trials:{},open:new Set}),O={postgres:"PostgreSQL",mysql:"MySQL",mariadb:"MariaDB",sqlite:"SQLite"},Ne={problem:0,warning:1,info:2},Oe=String.raw`^\s*(?:\/\*[\s\S]*?\*\/\s*)*\(?\s*`,qt=new RegExp(`${Oe}(?:SELECT|WITH|VALUES|TABLE|INSERT|UPDATE|DELETE|REPLACE|MERGE)\\b`,"i"),Et=new RegExp(`${Oe}(?:SELECT|WITH)\\b`,"i"),Rt=/\bFOR\s+(?:NO\s+KEY\s+)?(?:UPDATE|SHARE|KEY\s+SHARE)\b|\bLOCK\s+IN\s+SHARE\s+MODE\b/i,re=(t,e)=>`${t}:${e}`,V=t=>t.database!==void 0&&qt.test(t.sql),je=t=>V(t)&&t.database?.measurable!==!1&&t.database?.provider!=="sqlite"&&Et.test(t.sql)&&!Rt.test(t.sql);function ze(t,e){let[n,...a]=(t.findings[e.id]??[]).filter(s=>!s.unchecked).sort((s,i)=>Ne[s.severity]-Ne[i.severity]);return n?`<div class="clue ${n.severity}">${r(n.message)}${a.length?` <span class="more">and ${a.length} more</span>`:""}</div>`:""}var ce=t=>`<button class="explain-link" data-action="fix-open" data-id="${r(t.id)}">Fix the N+1 \u203A</button>`;function De(t){return V(t)?`<button class="explain-link" data-action="explain-open" data-id="${r(t.id)}">Explain \u203A</button>`:""}function He(t,e,n,a){let s=r(e.id),i=t.tabs[e.id],o=(u,c,h)=>`<button class="qtab${i===u?" on":""}" data-action="query-tab" data-tab="${u}" data-id="${s}">${c}<small>${h}</small></button>`,l=t.fixes&&"fixes"in t.fixes?t.fixes.fixes[e.id]?.options[0]:void 0,m=`<div class="qtabs">${[n>1?o("fix","Fix the N+1",l?Fe(l):""):"",V(e)?o("explain","Explain plan","estimated"):"",je(e)?o("measure","Measure it",i==="measure"?"ran it, rolled back":"runs it, rolled back"):""].join("")}<span class="spacer"></span><button class="link" data-action="copy" data-id="${s}">Copy runnable SQL</button><button class="close" data-action="query-close" data-id="${s}">Close \u2715</button></div>`,d=i==="fix"?Lt(t,e,a):At(t,e,n);return`<tr class="tools"><td></td><td colspan="4">${m}${d}</td></tr>`}var Fe=t=>`${w(t.queries,"query","queries")} instead of ${t.instead}`;function Lt(t,e,n){let a=t.fixes;if(!a||"loading"in a)return'<div class="said">Reading the loop\u2026</div>';if("error"in a)return`<div class="said">Couldn't read the loop: ${r(a.error)}</div>`;let s=a.fixes[e.id];if(!s)return'<div class="said">No fix is known for this one.</div>';let i=(u,c)=>u?`${c}${r(H(u.file,n))}:${u.line}`:"",{varying:o,source:l}=s,p=o?.values.length&&`: ${o.values.map(u=>r(JSON.stringify(u))).join(", ")}${o.count>o.values.length?", \u2026":""}`,m=[`<b>${r(s.operation)}</b> ran ${s.times} times${i(s.origin," from ")}`,o?`, once for each <span class="mono">${r(o.path)}</span>${p||""}.`:".",l?` They are the ${l.rows} rows <b>${r(l.operation)}</b> read just before${i(l.origin,", at ")}${s.relation?`: ${r(s.relation)} in your EF Core model`:""}.`:s.relation?` ${r(s.relation)} in your EF Core model.`:"",s.confidence?` <span class="confidence ${s.confidence}">${Pt[s.confidence]}</span>`:""].join(""),d=s.options.map(u=>`<div class="h">${r(u.title)}<small>${Fe(u)}</small></div>
      <pre class="fix-code">${u.lines.map(c=>`<span${c.added?' class="added"':""}>${It(c.text)}</span>`).join(`
`)}</pre>
      <div class="after"><span>${r(u.note??"")}</span>${de(u.lines.map(c=>c.text).join(`
`))}</div>`);return`<div class="said"><span>${m}</span></div>${s.note?`<div class="said"><span>${r(s.note)}</span></div>`:""}${d.join("")}`}var Pt={high:"High confidence",medium:"Medium confidence",low:"Low confidence"},It=t=>t.split(/("(?:[^"\\]|\\.)*"|\/\*.*?\*\/|\/\/.*$)/).map((e,n)=>n%2?`<span class="${e.startsWith('"')?"str":"cm"}">${r(e)}</span>`:r(e)).join("");function At(t,e,n){let a=t.tabs[e.id],s=t.findings[e.id],i=s?.length?oe(t,e,{engine:"postgres",version:"",tables:[],findings:s},"explain"):"";if(!V(e))return`${i}<div class="said">${e.database?"The database has no plan for this statement.":"The connection that ran this query is not one the profiler can ask."}</div>`;if(!a)return`${i}<div class="said">Explain plan asks the database for its estimate, without running the query.${je(e)?" Measure it runs a read in a transaction that is rolled back.":""}</div>`;let o=(a==="explain"?t.estimates:t.measures)[e.id];if(!o||"loading"in o)return`<div class="said">${a==="measure"?"Running it in a transaction that is rolled back\u2026":"Asking the database\u2026"}</div>`;if("error"in o)return`<div class="said">Couldn't get the plan: ${r(o.error)}</div>`;let{analysis:l}=o,p=l.plan,m=`<b>${O[l.engine]} ${r(l.version)}</b>`,d=n>1?` \xB7 for the first of the ${n}`:"",u=p?p.measured?" \xB7 measured, in a transaction rolled back":p.generic?" \xB7 estimated, without the parameters' values":p.approximate?" \xB7 estimated, with stand-ins for hidden values":" \xB7 estimated, not run":"",c=`raw:${e.id}:${a}`,h=p?`<button class="link" data-action="section" data-key="${r(c)}">${t.open.has(c)?"Hide the database's plan":"Show the database's plan"}</button>`:"",x=`<div class="said"><span>${m}${d}${u}</span>${h}</div>`;if(!p)return`${x}<div class="said">${r(l.noPlan?.message??"No plan.")}</div>${oe(t,e,l,a)}`;let b=new Set(l.findings.map(T=>T.step)),f=[],g=0,v=(T,q)=>{for(let k of T)f.push(Nt(k,q,b.has(g))),g+=1,v(k.children,q+1)};v(p.steps,0);let y=t.open.has(c)?`<pre class="raw-plan mono">${r(p.raw)}</pre>`:"";return`${x}${y}<div class="steps">${f.join("")}</div>${oe(t,e,l,a)}`}function Nt(t,e,n){let a=t.relation??t.table,s=[a?`<b>${r(a)}</b>`:"",t.index?`<span class="detail mono">${r(t.index)}</span>`:"",t.lookup?`<span class="detail mono">${r(t.lookup)}</span>`:"",t.filter?`<span class="detail mono">filter: ${r(t.filter)}</span>`:"",t.keys?.length?`<span class="detail mono">${r(t.keys.join(", "))}</span>`:"",t.temporary?'<span class="badge plain">temporary</span>':"",t.onDisk?'<span class="badge problem">on disk</span>':""].filter(Boolean),i=t.notes?.length?`<span class="notes">${r(t.notes.join(" \xB7 "))}</span>`:"",o=t.measured,l=o?`${Ce(o.rows)}${o.loops>1?` \xB7 ${o.loops} loops`:""}${o.ms===void 0?"":` \xB7 ${$(o.ms)}`}`:t.rows===void 0?"":`~${Ce(t.rows)}${t.cost===void 0?"":` \xB7 cost ${le(t.cost).toLocaleString("en-US")}`}`;return`<div class="step${n?" flagged":""}"><span class="tree mono" style="padding-left:${e*14}px">${e?"\u2514\u2500":""}</span>${Mt(t)}<span class="what">${s.join(" ")}${i}</span><span class="rows">${l}</span></div>`}function Mt(t){switch(t.access){case"full":return'<span class="badge problem">Reads every row</span>';case"automatic-index":return'<span class="badge problem">Builds an index</span>';case"index-full":return'<span class="badge warning">Reads the whole index</span>';case"index":case"index-only":case"unique":return'<span class="badge index">Uses index</span>';default:return`<span class="badge plain">${r(t.label)}</span>`}}function oe(t,e,n,a){let s=n.findings.filter(d=>d.about==="query"),i=n.findings.filter(d=>d.about==="table"),o=[...new Set(i.map(d=>d.table).filter(Boolean))],l=`table:${e.id}:${a}`,p=s.length?`<div class="h">What it finds</div>${s.map((d,u)=>Me(t,e,n,d,`${a}${u}`)).join("")}`:'<div class="said">Nothing to fix in how it reads.</div>',m=i.length?`<div class="fold"><button class="link" data-action="section" data-key="${r(l)}">${t.open.has(l)?"\u25BE":"\u25B8"}</button> <b>About the table${o.length>1?"s":""} ${r(o.join(", "))}</b> \xB7 ${i.length} note${i.length>1?"s":""}, whatever the query <button class="link" data-action="section" data-key="${r(l)}">${t.open.has(l)?"Hide":"Show"}</button></div>${t.open.has(l)?i.map((d,u)=>Me(t,e,n,d,`${a}t${u}`)).join(""):""}`:"";return p+m}function Me(t,e,n,a,s){let i=a.docs?`<a class="docs" href="${r(a.docs)}" target="_blank" rel="noopener">${a.docs.startsWith("https://learn.microsoft.com/")?"EF Core docs":`${O[n.engine]} manual`}</a>`:"<span></span>";return`<div class="find"><span>${a.unchecked?'<span class="badge plain">not checked</span>':`<span class="badge ${a.severity}">${a.severity}</span>`}</span><div class="what"><span class="msg">${r(a.message)}</span>${Ct(t,e,n,a,s)}</div>${i}</div>`}function Ct(t,e,n,a,s){let i=a.fix;if(!i)return"";let o=`sql:${e.id}:${s}`,l=i.code??i.prisma,p=l??i.sql,m=[p?de(p):"",l&&i.sql?`<button class="link" data-action="section" data-key="${r(o)}">${t.open.has(o)?"Hide SQL":"Show SQL"}</button>`:""],d=i.index!==void 0&&i.sql!==void 0,u=n.engine==="postgres"||n.engine==="sqlite",c=d?Ot(t,e,i.index,u):{link:"",result:""},h=p?`<div class="line"><span class="mono">${r(p)}</span>${m.join("")}${c.link}</div>`:c.link?`<div class="line">${c.link}</div>`:"",x=l&&i.sql&&t.open.has(o)?`<div class="line"><span class="mono">${r(i.sql)}</span>${de(i.sql)}</div>`:"";return`<span class="fix">${r(i.text)}</span>${h}${x}${c.result}`}function Ot(t,e,n,a){if(!a)return{link:'<span class="sub">Try this index: MySQL and MariaDB commit a CREATE INDEX at once, so it cannot be tried and undone.</span>',result:""};let s=t.trials[re(e.id,n)],i=s!==void 0&&"loading"in s,o=`<button class="link" data-action="trial" data-id="${r(e.id)}" data-index="${r(n)}"${i?" disabled":""}>${i?"Trying\u2026":"Try this index"}</button>`;if(!s||i)return{link:o,result:""};if("error"in s)return{link:o,result:`<div class="tried failed">Couldn't try it: ${r(s.error)}</div>`};let{trial:l}=s,p=Qe(l.plan.steps),m=l.before!==void 0&&l.after!==void 0?`, cost ${le(l.before).toLocaleString("en-US")} \u2192 ${le(l.after).toLocaleString("en-US")}`:"",d=l.used?`\u2713 With the index, the database uses it${p?`: ${r(p.label)}`:""}${m}.`:l.inconclusive?r(l.inconclusive):l.serves?"At this size the database still reads every row, which is cheaper for now; told to avoid that, it uses the index.":"With the index, the database still does not use it for this query.",u=l.used||l.serves?"":l.inconclusive?" inconclusive":" unused",c=l.runs,h=c?.beforeMs!==void 0&&c.afterMs!==void 0?`<div>Measured, median of ${c.after.length} runs: ${$(c.beforeMs)} without it, ${$(c.afterMs)} with it.</div>`:l.unmeasured?`<div class="sub">${r(l.unmeasured)}</div>`:"",x=l.upkeep?`<div class="sub">Keeping it: ${jt(l.upkeep.indexBytes)} on disk, written again on every insert and delete, and on updates of its columns${l.upkeep.writes===void 0?"":`; the table had ${Math.round(l.upkeep.writes).toLocaleString("en-US")} rows written since its statistics were reset`}.</div>`:"",b=l.recounted?` Building it recorded the table's row count in pg_class, ${l.recounted.before===void 0?"unknown":Math.round(l.recounted.before).toLocaleString("en-US")} \u2192 ${Math.round(l.recounted.after??0).toLocaleString("en-US")}, which a rollback does not undo, as VACUUM would.`:"",f=`<button class="link" data-action="trial-download" data-id="${r(e.id)}" data-index="${r(n)}">Download comparison</button>`;return{link:o,result:`<div class="tried${u}">${d}${h}${x}<div class="sub">Created and rolled back in a transaction: your data and schema are as they were.${b} ${f}</div></div>`}}var jt=t=>t>=1024*1024?`${(t/1024/1024).toFixed(1)} MB`:`${Math.max(1,Math.round(t/1024)).toLocaleString("en-US")} kB`,Qe=t=>{for(let e of t){if(e.kind==="read"&&e.index)return e;let n=Qe(e.children);if(n)return n}},Ce=t=>{let e=Math.round(t);return`${e.toLocaleString("en-US")} ${e===1?"row":"rows"}`},le=t=>t>=100?Math.round(t):Math.round(t*100)/100,de=t=>`<button class="link" data-action="copy-text" data-copy="${r(t)}">Copy</button>`;function zt(t,e,n,a){e.token&&(e.toQueries?.(),e.expand(n,!0),t.tabs[n]="fix",t.fixes||Ue(t,e.base,e.token,a))}function pe(t,e,n,a){e.token&&(e.expand(n,!0),t.tabs[n]="explain",t.estimates[n]||Ve(t,e.base,e.token,n,"explain",a))}function W(t,e,n,a){let s=t.dataset.id,{base:i,token:o}=n;switch(t.dataset.action){case"explain-open":return s&&pe(e,n,s,a),a(),!0;case"fix-open":return s&&zt(e,n,s,a),a(),!0;case"query-tab":{let l=t.dataset.tab;return!s||!o||(e.tabs[s]===l?delete e.tabs[s]:l==="fix"?(e.tabs[s]=l,e.fixes||Ue(e,i,o,a)):(e.tabs[s]=l,(l==="explain"?e.estimates:e.measures)[s]||Ve(e,i,o,s,l,a)),a()),!0}case"query-close":return s&&(delete e.tabs[s],n.expand(s,!1)),a(),!0;case"trial-download":{let l=t.dataset.index,p=s&&l?e.trials[re(s,l)]:void 0;if(!p||!("trial"in p))return!0;let m=document.createElement("a");return m.href=URL.createObjectURL(new Blob([JSON.stringify(p.trial,null,2)],{type:"application/json"})),m.download=`ef-query-profiler-trial-${l}.json`,m.click(),setTimeout(()=>URL.revokeObjectURL(m.href),1e3),!0}case"trial":{let l=t.dataset.index;if(!s||!o||!l)return!0;let p=re(s,l);return e.trials[p]={loading:!0},a(),A(`${i}/api/profiles/${o}/queries/${s}/trial`,{method:"POST",body:JSON.stringify({index:l})}).then(m=>{e.trials[p]="error"in m?m:"problem"in m.body?{error:m.body.message}:{trial:m.body},a()}),!0}case"section":{let l=t.dataset.key,p=new Set(e.open);return p.delete(l)||p.add(l),e.open=p,a(),!0}case"copy-text":return navigator.clipboard.writeText(t.dataset.copy??"").then(()=>t.textContent="Copied"),!0;default:return!1}}async function Ue(t,e,n,a){t.fixes={loading:!0},a();let s=await A(`${e}/api/profiles/${n}/fixes`);t.fixes="error"in s?s:{fixes:s.body},a()}async function Ve(t,e,n,a,s,i){let o=s==="explain"?t.estimates:t.measures;o[a]={loading:!0};let l=await A(`${e}/api/profiles/${n}/queries/${a}/analysis${s==="measure"?"?measure=1":""}`);o[a]="error"in l?l:{analysis:l.body},i()}async function K(t,e){try{let n=await fetch(`${t}/api/profiles/${e}/findings`,{headers:{Accept:"application/json"}});return n.ok?await n.json():{}}catch{return{}}}function G(t,{onProfile:e,onResume:n,onClear:a}){let s,i=!1,o=()=>{document.hidden?(s?.close(),s=void 0,i=!0):s||(s=new EventSource(t),s.addEventListener("profile",l=>e(JSON.parse(l.data))),s.addEventListener("clear",()=>a()),s.addEventListener("open",()=>{i&&n(),i=!1}),s.addEventListener("error",()=>i=!0))};return document.addEventListener("visibilitychange",o),o(),()=>{document.removeEventListener("visibilitychange",o),s?.close()}}function B(t,e,n=1/0){let a=new Map;for(let s of[...t,...e])a.has(s.token)||a.set(s.token,s);return[...a.values()].sort((s,i)=>We(i)-We(s)).slice(0,n)}var We=t=>t.startedAt+(t.durationMs??0);var Dt=`
  --bg: #0d0f14; --chrome: #131722; --ink: #e6e9f2; --ink-2: #9aa3b8; --ink-3: #7f889c; --line: #252b3a;
  --accent: #7c9cff; --ok: #7ee2a8; --ok-soft: #0f2a1b; --bad: #ff8a80; --bad-soft: #3b0d0d;
  --warn: #f5b041; --warn-soft: #2a1f0a; --warn-row: #17140c; --bar: #7c9cff;
  --warn-mark: #f5b041; --bad-mark: #ff8a80; --shadow: 0 -8px 24px rgb(0 0 0 / 0.45);
  color-scheme: dark;`,Ke=`
  --bg: #ffffff; --chrome: #f5f6f9; --ink: #0d0f14; --ink-2: #4a5263; --ink-3: #7f889c; --line: #e3e6ee;
  --accent: #2f52d6; --ok: #146c43; --ok-soft: #dcf5e6; --bad: #b42318; --bad-soft: #fde4e1;
  --warn: #9a5800; --warn-soft: #fbf0dc; --warn-row: #fffaf0; --bar: #2f52d6;
  --warn-mark: #f59e0b; --bad-mark: #dc2626; --shadow: 0 -8px 24px rgb(13 15 20 / 0.08);
  color-scheme: light;`,ue=`
:host {${Dt}
  all: initial;
  font: 13px/1.45 ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
  color: var(--ink);
}
:host([data-theme="light"]) {${Ke}
}
@media (prefers-color-scheme: light) {
  :host([data-theme="system"]) {${Ke}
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
.confidence { display: inline-block; margin-left: 4px; font-size: 11.5px; color: var(--ink-3); }
.confidence.high { color: var(--ok); }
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
.find { display: grid; grid-template-columns: 88px 1fr auto; gap: 10px; padding: 10px 0; border-bottom: 1px solid var(--line); }
.find .badge { margin-left: 0; white-space: nowrap; }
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
`,Ge=`${ue}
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
.groups { display: flex; flex-wrap: wrap; gap: 4px; margin-bottom: 8px; }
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
`;var Be="ef-query-profiler:theme",_e=[["dark","Dark"],["light","Light"],["system","Auto"]],he=t=>_e.some(([e])=>e===t);function _(t){let e=null;try{e=localStorage.getItem(Be)}catch{}return he(e)?e:he(t.dataset.theme)?t.dataset.theme:"dark"}function J(t,e){t.dataset.theme=e;try{localStorage.setItem(Be,e)}catch{}}var j=t=>`<span class="themes" role="group" aria-label="Theme">${_e.map(([e,n])=>`<button type="button" data-action="theme" data-choice="${e}" aria-pressed="${e===t}"${e===t?' class="on"':""}>${n}</button>`).join("")}</span>`,X=t=>he(t.dataset.choice)?t.dataset.choice:void 0;function Je(t,e,n=[location.origin]){let a=Symbol.for("ef-query-profiler.tracker"),s=window,i=s[a];if(i)return i;let o={page:e,listeners:new Set,pageListeners:new Set};s[a]=o;let l=new URL(t,location.href).href.replace(/\/$/,""),p=window.fetch.bind(window);return window.fetch=async(m,d)=>{let u=new Request(m,d),c=new URL(u.url);if(!n.includes(c.origin)||c.href===l||c.href.startsWith(`${l}/`))return p(u);await o.pending;let h=o.page;if(!h)return p(u);let x=new Headers(u.headers);x.set("X-Debug-Parent",h);let b=await p(new Request(u,{headers:x})),f=b.headers.get("X-Debug-Token");if(f){let g=c.pathname.replace(/\.data$/,"").replace(/^\/(_root|_)$/,"/");for(let v of o.listeners)v({token:f,path:g})}return b},o}var z='<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><ellipse cx="8" cy="3.5" rx="5.5" ry="2"/><path d="M2.5 3.5v9c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2v-9"/><path d="M2.5 8c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2"/></svg>';function ee(t,e,n){switch(n){case"queries":return Ft(t,e);case"operations":return Ut(t,e);case"timeline":return Wt(e);case"warnings":return Gt(t,e);case"request":return _t(t,e)}}var te=(t,e,n)=>e==="request"&&!E(t)?"Run":n,Y=t=>t.model?`${t.model}.${t.action}`:t.action,Ye=(t,e)=>e.opId?t.operations.find(n=>n.id===e.opId):void 0,Ze=(t,e)=>e.origin??Ye(t,e)?.origin,Ht=(t,e)=>t.warnings.filter(n=>n.queryIds.includes(e.id)),fe=(t,e)=>{let n=JSON.stringify(t)??"";return n.length>e?`${n.slice(0,e)}\u2026`:n};function me(t,e){let n=e?.[0];if(!n)return'<td class="origin"><span class="sub">\u2013</span></td>';let a=Te(n,t.editor,t.root);return`<td class="origin"><span class="mono">${r(H(n.file,t.root))}:${n.line}</span>${a?`<div class="sub"><a href="${r(a)}">open in editor</a></div>`:""}</td>`}function ge(t){let e=t.warnings.filter(s=>s.kind==="n+1"),n=new Set,a=[];for(let s of t.queries){let i=e.find(o=>o.queryIds.includes(s.id));i?n.has(i)||(n.add(i),a.push({queries:t.queries.filter(o=>i.queryIds.includes(o.id)),repeated:!0})):a.push({queries:[s],repeated:!1})}return a}function Ft(t,e){if(!e.queries.length)return'<div class="empty">No queries in this request.</div>';let n=Math.max(...e.queries.map(s=>s.durationMs??0),1);return`<table><thead><tr><th>#</th><th>SQL \xB7 operation</th><th>Rows</th><th>Duration</th><th>Origin</th></tr></thead><tbody>${ge(e).map((s,i)=>{let[o]=s.queries,l=t.expanded.has(o.id),p=Ye(e,o),m=new Set(s.queries.flatMap(f=>Ht(e,f).map(g=>g.kind))),d=[s.repeated?`<span class="badge n1">N+1 \xD7${s.queries.length}</span>`:"",m.has("duplicate")?'<span class="badge duplicate">duplicate</span>':"",m.has("slow")?'<span class="badge slow">slow</span>':"",s.queries.some(f=>f.error)?'<span class="badge error">error</span>':""].join(""),u=p?Y(p):o.txId?`transaction ${o.txId}`:"EF Core",c=s.repeated?`${s.queries.length} times from the same place`:o.params.length?`params ${r(fe(o.params,120))}`:"",h=s.queries.reduce((f,g)=>f+(g.durationMs??0),0)/s.queries.length,x=m.has("slow")?"slow":s.repeated?"n1":"",b=l&&s.repeated?s.queries.map(f=>`<tr class="child"><td></td><td><div class="sub">params ${r(fe(f.params,120))}</div></td><td class="rows">${Z(f)}</td><td class="dur">${$(f.durationMs)}</td><td></td></tr>`).join(""):"";return`<tr class="${s.repeated||m.has("duplicate")?"warn":""}${l?" open":""}">
        <td class="num">${i+1}</td>
        <td>
          <div class="sql mono ${l?"formatted":"clip"}" data-action="expand" data-id="${r(o.id)}">${l?Pe(P(o.sql)):r(o.sql)}${d}</div>
          ${l?"":ze(t.analysis,o)}
          <div class="meta"><div class="sub">${r(u)}${c?` \xB7 ${c}`:""}${o.error?` \xB7 <span class="badge error">${r(o.error.code??"")}</span> ${r(o.error.message)}`:""}</div>${l?"":`<span class="links">${s.repeated?ce(o):""}${De(o)}</span>`}</div>
        </td>
        <td class="rows">${Qt(s.queries)}</td>
        <td class="dur">${s.repeated?`${s.queries.length} \xD7 ${$(h)}`:`<b>${$(o.durationMs)}</b>`}<div class="meter ${x}" style="width:${Math.max(4,(s.repeated?h:o.durationMs??0)/n*100)}%"></div></td>
        ${me(t,Ze(e,o))}
      </tr>${l?He(t.analysis,o,s.queries.length,t.root):""}${b}`}).join("")}</tbody></table>`}var Z=t=>t.rows!==void 0?`${t.rows.toLocaleString("en-US")}${et(t.rows)}`:t.changedRows!==void 0?`${t.changedRows.toLocaleString("en-US")} changed`:"\u2013",et=t=>`<span class="unit"> ${t===1?"row":"rows"}</span>`;function Qt(t){if(t.length===1)return Z(t[0]);let e=new Set(t.map(Z));if(e.size===1)return`${t.length} \xD7 ${[...e][0]}`;let n=t.reduce((a,s)=>a+(s.rows??0),0);return`${n.toLocaleString("en-US")}${et(n)} in all`}function Ut(t,e){if(!e.operations.length)return'<div class="empty">No EF Core operations in this request.</div>';let n=Math.max(...e.operations.map(s=>s.durationMs??0),1);return`<table><thead><tr><th>#</th><th>Operation \xB7 args</th><th>Duration</th><th>SQL</th><th>Rows</th><th>Origin</th></tr></thead><tbody>${e.operations.map((s,i)=>`<tr>
        <td class="num">${i+1}</td>
        <td><b>${r(Y(s))}</b>${s.error?'<span class="badge error">error</span>':""}
          ${s.args===void 0?"":`<div class="sub mono">${r(fe(s.args,200))}</div>`}
          ${s.error?`<div class="sub">${r(s.error.message)}</div>`:""}</td>
        <td class="dur"><b>${$(s.durationMs)}</b><div class="meter" style="width:${Math.max(4,(s.durationMs??0)/n*100)}%"></div></td>
        <td>${w(s.queryIds.length,"query","queries")}</td>
        <td class="rows">${Vt(e,s)}</td>
        ${me(t,s.origin)}
      </tr>`).join("")}</tbody></table>`}function Vt(t,e){let n=t.queries.find(a=>a.id===e.queryIds[0]);return n?Z(n):"\u2013"}function Wt(t){let e=[...t.operations.map(d=>d.startMs+(d.durationMs??0)),...t.queries.map(d=>d.startMs+(d.durationMs??0))],n=Math.max(t.durationMs??0,...e,1),a=(d,u,c)=>`<i class="${c}" style="left:${d/n*100}%;width:${(u??0)/n*100}%"></i>`,s=d=>{let u=new Set(t.warnings.filter(c=>c.queryIds.some(h=>d.includes(h))).map(c=>c.kind));return u.has("slow")?"slow":u.has("n+1")?"n1":""},i=[],o=new Map;for(let d of t.operations){let u=`${Y(d)}@${d.origin?.[0]?.file}:${d.origin?.[0]?.line}`;o.set(u,[...o.get(u)??[],d])}for(let d of o.values()){let u=`${Y(d[0])}${d.length>1?` \xD7${d.length}`:""}`;i.push(`<div class="label" title="${r(u)}">${r(u)}</div><div class="track">${d.map(c=>a(c.startMs,c.durationMs,s(c.queryIds))).join("")}</div>`)}let l=t.queries.filter(d=>!d.opId),p=new Map;for(let d of l)p.set(d.txId??d.fingerprint,[...p.get(d.txId??d.fingerprint)??[],d]);for(let[d,u]of p){let c=u[0].txId===d?`transaction ${d}`:u[0].sql.slice(0,48);i.push(`<div class="label mono" title="${r(u[0].sql)}">${r(c)}</div><div class="track">${u.map(h=>a(h.startMs,h.durationMs,`raw ${s([h.id])}`)).join("")}</div>`)}return`<div class="timeline"><div></div><div class="axis">${[0,.25,.5,.75,1].map(d=>`<span style="left:${d*100}%">${Math.round(n*d)} ms</span>`).join("")}</div>${i.join("")}</div>
    <div class="hint">Operations and the SQL outside them, over the ${$(t.durationMs)} of the ${E(t)?"request":"run"}.</div>`}var Kt={"n+1":t=>`The same statement ran ${t} times: likely an N+1. Load it once with Include() or a single query.`,duplicate:t=>`The same SQL with the same parameters ran ${t} times.`,slow:()=>"This query took 100 ms or more.",truncated:(t,{summary:e})=>e.unrecordedQueries?`${(e.queryCount+e.unrecordedQueries).toLocaleString("en-US")} queries: the first ${e.queryCount.toLocaleString("en-US")} are here, the rest were only counted.`:"More than 1,000 queries: the rest were not recorded."};function Gt(t,e){return e.warnings.length?`<table><thead><tr><th>Kind</th><th>What</th><th>Origin</th></tr></thead><tbody>${e.warnings.map(a=>{let s=e.queries.find(i=>i.id===a.queryIds[0]);return`<tr class="warn">
        <td><span class="badge ${a.kind==="n+1"?"n1":a.kind==="truncated"?"slow":a.kind}">${a.kind==="n+1"?"N+1":a.kind}</span></td>
        <td>${r(Kt[a.kind](a.queryIds.length,e))}${s?`<div class="sub mono sql clip">${r(s.sql)}</div>`:""}${a.kind==="n+1"&&s?`<div class="links">${ce(s)}</div>`:""}</td>
        ${s?me(t,Ze(e,s)):"<td></td>"}
      </tr>`}).join("")}</tbody></table>`:'<div class="empty">No warnings. Nice.</div>'}var Bt={script:{note:"an app that never served: its whole run",name:"App"},startup:{note:"what the app did before it served",name:"App"},task:{note:"one run of ProfileTaskAsync()",name:"Task"},background:{note:"queries outside any request, until 200 ms passed with none",name:"Started at"}};function _t(t,e){let n=`${t.base}/api/profiles/${e.token}`,a=Bt[e.kind];return Xe(a?[["Kind",`${e.kind} <span class="sub">(${a.note})</span>`],[a.name,`<span class="mono">${r(e.request.url||"\u2013")}</span>`],["Duration",$(e.durationMs)],["Time in database",`${$(e.summary.dbTimeMs)} <span class="sub">(busy time; queries in parallel count once)</span>`],["Started",new Date(e.startedAt).toLocaleString()],["Token",`<span class="mono">${r(e.token)}</span>`],["JSON",`<a href="${r(n)}" target="_blank" rel="noopener">${r(n)}</a>`]]:[["Method",r(e.request.method)],["URL",`<span class="mono">${r(e.request.url)}</span>`],["Status",`<span class="status tone-${M(e.response?.status)}">${C(e)||"\u2013"}</span>`],["Kind",e.kind],["Duration",$(e.durationMs)],["Time in database",`${$(e.summary.dbTimeMs)} <span class="sub">(busy time; queries in parallel count once)</span>`],["Started",new Date(e.startedAt).toLocaleString()],["Framework",r(e.framework.name)],["Token",`<span class="mono">${r(e.token)}</span> <span class="sub">(X-Debug-Token)</span>`],["JSON",`<a href="${r(n)}" target="_blank" rel="noopener">${r(n)}</a>`]])}var Xe=t=>`<dl>${t.map(([e,n])=>`<dt>${e}</dt><dd>${n}</dd>`).join("")}</dl>`;function st(t){return t.minimized?Xt(t):[t.open?en(t):"",Jt(t),t.showRecent?Yt(t):""].join("")}function at(t){let e=t.page?[t.page,...t.calls]:t.calls;return{requests:e.length,queries:e.reduce((n,a)=>n+a.summary.queryCount,0),dbTimeMs:e.reduce((n,a)=>n+a.summary.dbTimeMs,0),warnings:e.reduce((n,a)=>n+a.warningCount,0),errors:e.reduce((n,a)=>n+a.summary.errorCount,0)}}function Jt(t){let{page:e}=t,n=at(t),a=e?`${L(e)}
       <span class="url">${r(e.request.url)}</span>
       ${t.calls.length?`<span><b>${t.calls.length}</b> ${t.calls.length===1?"call":"calls"}</span>`:""}
       <span><b>${n.queries}</b> ${n.queries===1?"query":"queries"}</span>
       <span class="db"><b>${$(n.dbTimeMs)}</b> in DB</span>
       ${n.warnings?`<span><i class="dot"></i>${tt(n.warnings,"warning")}</span>`:""}
       ${n.errors?`<span><i class="dot bad"></i>${tt(n.errors,"error")}</span>`:""}`:'<span class="url">No profile for this page yet</span>';return`<div class="strip">
    <button class="summary" data-action="toggle" aria-expanded="${t.open}" title="${t.open?"Close":"Open"} the database profiler">${a}</button>
    ${t.pinned?'<button class="chip" data-action="follow">Back to this page</button>':""}
    <button class="chip${t.showRecent?" on":""}" data-action="recent">Recent <span class="paren">(</span>${t.recent.length}<span class="paren">)</span></button>
    ${j(t.theme)}
    <span class="brand">${z}<span class="brand-name">Query Profiler</span></span>
    <button class="chip" data-action="minimize" title="Minimize" aria-label="Minimize">\u25BE</button>
  </div>`}var tt=(t,e)=>`${t}<span class="word"> ${t===1?e:`${e}s`}</span>`;function Xt(t){let e=at(t);return`<button class="pill" data-action="restore" title="Open the database profiler">${z}${t.page?`<b>${e.queries}</b> ${e.queries===1?"query":"queries"} \xB7 ${$(e.dbTimeMs)}`:"Query Profiler"}${e.warnings?` \xB7 <i class="dot"></i>${e.warnings}`:""}</button>`}function Yt(t){let e=`<div class="recent-head"><b>Recent</b>${t.recent.length?'<button type="button" class="clear" data-action="clear" title="Remove every stored request">Clear</button>':""}</div>`;return t.recent.length?`<div class="recent">${e}${t.recent.map(n=>`<button data-action="pick" data-token="${r(n.token)}" class="${n.token===t.profile?.token?"on":""}">
        ${L(n)} ${r(n.request.url)}
        <div class="sub">${E(n)?`${n.kind} \xB7 `:""}${w(n.summary.queryCount,"query","queries")} \xB7 ${$(n.summary.dbTimeMs)}${n.warningCount?` \xB7 ${w(n.warningCount,"warning")}`:""}</div>
      </button>`).join("")}</div>`:`<div class="recent">${e}<div class="empty">No requests yet</div></div>`}var Zt=[["requests","Requests"],["queries","Queries"],["operations","Operations"],["timeline","Timeline"],["warnings","Warnings"],["request","Request"]];function en(t){let{profile:e}=t,n={...t.page?{requests:1+t.calls.length}:{},...e?{queries:e.queries.length,operations:e.operations.length,warnings:e.warnings.length}:{}},a=Zt.map(([i,o])=>`<button class="tab${t.tab===i?" on":""}" data-action="tab" data-tab="${i}">${e?te(e,i,o):o}${n[i]===void 0?"":` (${n[i]})`}</button>`).join(""),s=e?`<a href="${r(`${t.base}/${e.token}`)}" target="_blank" rel="noopener">Open full profile</a>`:"";return`<div class="panel" style="height:${t.height}px">
    <div class="handle" data-drag title="Drag to resize"></div>
    <div class="tabs">${a}<span class="spacer"></span>${s}${j(t.theme)}</div>
    <div class="body">${t.tab==="requests"?it(t):e?tn(t,e):'<div class="empty">Open a page or run a request to see what the database did.</div>'}</div>
  </div>`}function nt(t,e,n){let a=e.token===t.profile?.token,s=n!=="page",i=s?`<span class="branch${n==="last call"?" last":""}"><i></i></span>`:"";return`<tr class="${s?"child":"main"}${a?" on":""}" data-action="select" data-token="${r(e.token)}">
    <td>${i}${L(e)}</td>
    <td><span class="mono">${r(e.request.url)}</span><div class="sub">${e.kind}${e.warningCount?` \xB7 <i class="dot"></i>${w(e.warningCount,"warning")}`:""}</div></td>
    <td>${w(e.summary.queryCount,"query","queries")}</td>
    <td class="dur">${$(e.summary.dbTimeMs)}<div class="sub">${$(e.durationMs)} total</div></td>
  </tr>`}function it(t){return t.page?`<table class="requests"><thead><tr><th>Request</th><th>URL</th><th>Queries</th><th>In DB</th></tr></thead><tbody>${[nt(t,t.page,"page"),...t.calls.map((n,a)=>nt(t,n,a===t.calls.length-1?"last call":"call"))].join("")}</tbody></table>
    <div class="hint">The page and the calls it made. Pick one to see its queries.</div>`:'<div class="empty">No profile for this page yet.</div>'}function tn(t,e){return t.tab==="requests"?it(t):ee(t,e,t.tab)}var ct="ef-query-profiler:ui",pt=20,rt=pt+20,be=t=>t.filter(e=>e.kind!=="background").slice(0,pt),ne=class extends HTMLElement{#n=this.attachShadow({mode:"open"});#d;#r;#t=[];#p=!1;#u=!1;#s;#l;#e={base:"/_profiler",root:"",editor:"vscode",calls:[],recent:[],open:!1,minimized:!1,showRecent:!1,pinned:!1,tab:"requests",height:Math.round(window.innerHeight*.4),expanded:new Set,analysis:N(),theme:"dark"};connectedCallback(){this.#e.base=this.dataset.base??this.#e.base,this.#e.editor=this.dataset.editor??this.#e.editor,Object.assign(this.#e,sn()),this.#e.theme=_(this),this.dataset.theme=this.#e.theme,this.#n.addEventListener("click",this.#w),this.#n.addEventListener("pointerdown",this.#y),this.#f()}disconnectedCallback(){this.#d?.(),this.#s?.listeners.delete(this.#v),this.#s?.pageListeners.delete(this.#$)}async#f(){let{base:e}=this.#e,[n,a]=await Promise.all([S(`${e}/api/meta`),S(`${e}/api/profiles?limit=${rt}`)]);if(!n)return;this.#e.root=n.root??"",this.#p=n.analysis===!0,this.#u=this.#p||n.findings===!0,this.#e.recent=be(a??[]),this.#d=G(`${e}/api/stream`,{onProfile:o=>this.#g(o),onResume:()=>{this.#c()},onClear:()=>this.#a()}),this.#s=Je(e),this.#s.listeners.add(this.#v),this.#s.pageListeners.add(this.#$),nn(()=>{this.#l=location.pathname,this.#x()});let s=location.pathname+location.search,i=this.dataset.token??this.#e.recent.find(o=>o.kind==="document"&&o.request.url===s)?.token;i?await this.#i(i,!0):this.#o()}async#i(e,n){n&&this.#b(e),this.#e.pinned=!n;let[a,s]=await Promise.all([this.#m(e),S(`${this.#e.base}/api/profiles?parent=${e}`)]);this.#e.page=a,this.#e.calls=(s??[]).reverse(),await this.#h(e)}async#m(e){let n=this.#e.recent.find(p=>p.token===e);if(n)return n;let a=await S(`${this.#e.base}/api/profiles/${e}`);if(!a)return;let{operations:s,queries:i,warnings:o,...l}=a;return{...l,warningCount:o.length}}async#h(e){let n=await S(`${this.#e.base}/api/profiles/${e}`);if(n){this.#e.profile=n,this.#e.expanded=new Set;let a=N();this.#e.analysis=a,this.#u&&K(this.#e.base,n.token).then(s=>{a.findings=s,this.#o()})}this.#o()}#g(e){let n=this.#e;n.recent=be(B([e],n.recent)),e.token===n.page?.token&&(n.page=e),n.page&&e.parentToken===n.page.token&&(n.calls=[...n.calls.filter(a=>a.token!==e.token),e]),this.#o()}async#c(){let{base:e,page:n}=this.#e,[a,s]=await Promise.all([S(`${e}/api/profiles?limit=${rt}`),n&&S(`${e}/api/profiles?parent=${n.token}`)]),i=this.#e;i.recent=be(a??[]),s&&n?.token===i.page?.token&&(i.calls=s.reverse()),this.#o()}#a(){this.#e.recent=[],this.#e.calls=[],this.#o()}#x(){let e=this.#l,n=e&&[...this.#t].reverse().find(a=>a.path===e);n&&(this.#l=void 0,this.#t=[],this.#e.pinned?this.#b(n.token):this.#i(n.token,!0))}#$=e=>{this.#e.pinned?this.#b(e):this.#i(e,!0)};#v=e=>{this.#t.push(e),this.#x()};#b(e){this.#r=e,this.#s&&(this.#s.page=e)}#w=e=>{let n=e.target.closest("[data-action]");if(!n||n.tagName==="A")return;e.stopPropagation();let a=this.#e,s={base:a.base,token:a.profile?.token,expand:(i,o)=>{let l=new Set(a.expanded);o?l.add(i):l.delete(i),a.expanded=l},toQueries:()=>a.tab="queries"};if(!W(n,a.analysis,s,()=>this.#o())){switch(n.dataset.action){case"toggle":a.open=!a.open,a.showRecent=!1;break;case"tab":a.tab=n.dataset.tab;break;case"theme":{let i=X(n);i&&(J(this,i),a.theme=i);break}case"minimize":a.minimized=!0,a.open=!1,a.showRecent=!1;break;case"restore":a.minimized=!1;break;case"recent":a.showRecent=!a.showRecent;break;case"clear":U(a.base).then(i=>i&&this.#a());return;case"select":a.tab="queries",this.#h(n.dataset.token);return;case"pick":{let i=a.recent.find(o=>o.token===n.dataset.token);if(a.showRecent=!1,a.open=!0,i){let o=i.parentToken??i.token;this.#i(o,o===this.#r)}return}case"follow":this.#r&&this.#i(this.#r,!0);return;case"expand":{let i=n.dataset.id,o=new Set(a.expanded);o.delete(i)||o.add(i),a.expanded=o;break}case"copy":{let i=a.profile?.queries.find(o=>o.id===n.dataset.id);i&&navigator.clipboard.writeText(P(F(i))).then(()=>n.textContent="Copied");return}}dt(a),this.#o()}};#y=e=>{if(!e.target.closest("[data-drag]"))return;e.preventDefault();let a=i=>{let o=window.innerHeight-i.clientY-34;this.#e.height=Math.min(Math.max(o,120),window.innerHeight-34-40);let l=this.#n.querySelector(".panel");l&&(l.style.height=`${this.#e.height}px`)},s=()=>{window.removeEventListener("pointermove",a),window.removeEventListener("pointerup",s),dt(this.#e)};window.addEventListener("pointermove",a),window.addEventListener("pointerup",s)};#o(){let e=this.#n.querySelector(".body")?.scrollTop??0;this.#n.innerHTML=`<style>${ue}</style>${st(this.#e)}`;let n=this.#n.querySelector(".body");n&&(n.scrollTop=e)}},lt="ef-query-profiler:navigated";function nn(t){let e=window.history;if(addEventListener("popstate",t),addEventListener(lt,t),!e.queryProfiler){e.queryProfiler=!0;for(let n of["pushState","replaceState"]){let a=e[n].bind(e);e[n]=(...s)=>{a(...s),dispatchEvent(new Event(lt))}}}}function sn(){try{return JSON.parse(localStorage.getItem(ct)??"{}")}catch{return{}}}function dt({open:t,minimized:e,tab:n,height:a}){try{localStorage.setItem(ct,JSON.stringify({open:t,minimized:e,tab:n,height:a}))}catch{}}var ve=()=>({open:new Set}),an=6;function ut(t,e,n){let a=Object.values(n).reduce((u,c)=>u+(c??0),0),{state:s}=t,i=s!==void 0&&"loading"in s,p=`<div class="session-head"><h2>Analysis of the session</h2>${a?`<button class="analyze" data-action="session-analyze"${i?" disabled":""}>${i?"Analyzing\u2026":s?"Analyze again \u203A":"Analyze the session \u203A"}</button>${i?'<button class="link" data-action="session-cancel">Cancel</button>':""}`:""}</div>`,m=u=>`<section class="session">${p}<div class="lead">${u}</div></section>`;if(!a)return m("Nothing to analyze yet. Open a page of your app.");if(!s)return m(`Asks your database for the plan of every distinct statement in the last ${I(n)} (the same SQL with other values counts once), and ranks indexes and fixes by the time observed in the statements they touch: the time at stake, not time they would save. Nothing is run.`);if("loading"in s)return m("Asking the database about each statement\u2026");if("error"in s)return m(`Couldn't analyze the session: ${r(s.error)}`);let{session:d}=s;return d.shapes?`<section class="session">${p}<div class="lead">${on(t,d)}</div>${rn(t,d)}
    ${ln(t,e,d)}
    ${cn(t,e,d.rules)}
    ${pn(d.tables)}
    ${un(d)}</section>`:m(`No statement in the last ${I(d.kinds)} is one the database can be asked about.`)}function on(t,e){let n=w(e.shapes,"distinct statement"),a=e.analyzed===e.shapes?n:`${e.analyzed} of ${n}`,s=e.databases.length?e.databases.map(m=>`<b>${O[m.engine]} ${r(m.version)}</b>`).join(", "):"the database",i=e.skipped?` ${w(e.skipped,"statement")} could not be planned: several statements sent together, SQL recorded only in part, or a connection the profiler cannot ask.`:"",o=e.left?` Only the ${e.analyzed+e.skipped+e.failed.length} with the most time were asked about; ${w(e.left,"more statement")} ${e.left===1?"was":"were"} left out.`:"",l=e.sample==="median"?"its median run, by duration":"its slowest run, which may carry unusual values",p=e.failed.length?` The database could not plan ${w(e.failed.length,"statement")}. ${D(t,"failed","Show why","Hide")}`:"";return`${a} in ${I(e.kinds)}, each planned by ${s} once, through ${l}. Nothing was run.${i}${o}${p}`}function rn(t,e){return t.open.has("failed")?e.failed.map(n=>`<div class="shape"><div class="sql mono clip">${r(n.sql)}</div><span class="sub">${r(n.message)}</span></div>`).join(""):""}function ln(t,e,n){if(!n.indexes.length)return'<h3>Indexes to add</h3><div class="lead">None: no index would help the statements it planned.</div>';let a=Math.max(...n.indexes.map(i=>i.totalMs),.01);return`<h3>Indexes to add</h3><table><thead><tr><th>Index</th><th>Fixes</th><th>Runs</th><th>Time observed</th><th>Where</th></tr></thead><tbody>${n.indexes.map(i=>`<tr>
        <td>${dn(t,e,i)}</td>
        <td class="n">${w(i.shapes.length,"query","queries")}</td>
        <td class="n">${i.runs}</td>
        <td class="dur">${$(i.totalMs)}${we(i.totalMs,a)}</td>
        <td class="routes mono">${i.routes.map(r).join(" \xB7 ")}</td>
      </tr>`).join("")}</tbody></table>`}function dn(t,e,n){let a=n.code??n.prisma??n.sql??n.name,s=`sql:${n.name}`,i=`queries:${n.name}`,[o]=n.shapes,l=[$e(a),(n.code??n.prisma)&&n.sql?D(t,s,"Show SQL","Hide SQL"):"",n.shapes.length===1&&o?xe(e,o.example,"Open the query \u203A"):D(t,i,`Show the ${n.shapes.length} queries`,"Hide the queries")].join(""),p=n.covers.length?`<div class="sub">Also serves the queries ${n.covers.map(u=>`<span class="mono">${r(u)}</span>`).join(", ")} was suggested for.</div>`:"",m=(n.code??n.prisma)&&n.sql&&t.open.has(s)?`<div class="line"><span class="mono">${r(n.sql)}</span>${$e(n.sql)}</div>`:"",d=t.open.has(i)?n.shapes.map(u=>`<div class="shape"><div class="sql mono clip">${r(u.sql)}</div><span class="sub">${w(u.runs,"run")} \xB7 ${$(u.totalMs)}</span>${xe(e,u.example,"Open")}</div>`).join(""):"";return`<span class="mono">${r(a)}</span><span class="on-table">on ${r(n.table)}</span><div class="acts">${l}</div>${p}${m}${d}`}function cn(t,e,n){if(!n.length)return'<h3>What the rules find</h3><div class="lead">Nothing to fix in how they read.</div>';let a=0,s=n.filter(c=>c.severity==="problem"||c.severity==="warning"&&++a<=an),i=n.filter(c=>!s.includes(c)),o=t.open.has("rules"),l=Math.max(...n.map(c=>c.totalMs),.01),p=(o?[...s,...i]:s).map(c=>`<tr>
        <td class="n"><span class="badge ${c.severity}">${c.severity}</span></td>
        <td>${r(c.message)}</td>
        <td class="n">${c.shapes}</td>
        <td class="n">${c.runs}</td>
        <td class="dur">${$(c.totalMs)}${we(c.totalMs,l)}</td>
        <td class="n">${xe(e,c.example,"Open")}</td>
      </tr>`).join(""),m=i.filter(c=>c.severity==="warning").length,d=i.length-m,u=i.length?`<div class="fold">${D(t,"rules","\u25B8","\u25BE")} <b>${[m?w(m,"more warning"):"",d?w(d,"info finding"):""].filter(Boolean).join(" and ")}</b> ${D(t,"rules","Show","Hide")}</div>`:"";return`<h3>What the rules find</h3><table><thead><tr><th></th><th>Finding</th><th>Queries</th><th>Runs</th><th>Time observed</th><th></th></tr></thead><tbody>${p}</tbody></table>${u}`}function pn(t){if(!t.length)return"";let e=Math.max(...t.map(a=>a.totalMs),.01);return`<h3>Tables</h3><table><thead><tr><th>Table</th><th>Queries</th><th>Runs</th><th>Time observed</th><th>Read in full</th></tr></thead><tbody>${t.map(a=>`<tr>
        <td><b>${r(a.table)}</b></td>
        <td class="n">${a.shapes}</td>
        <td class="n">${a.runs}</td>
        <td class="dur">${$(a.totalMs)}${we(a.totalMs,e)}</td>
        <td class="n">${a.fullReads?`${a.fullReads} of ${w(a.shapes,"query","queries")}`:"\u2013"}</td>
      </tr>`).join("")}</tbody></table>`}function un(t){if(!t.notes.length)return"";let[e]=t.databases,n=t.databases.length===1&&e?`${O[e.engine]} manual`:"Manual";return`<div class="h">About the tables, whatever the query</div>${t.notes.map(a=>hn(a,n)).join("")}`}function hn(t,e){let n=t.fix?.code??t.fix?.prisma??t.fix?.sql,a=t.fix?`<span class="fix">${r(t.fix.text)}</span>${n?`<div class="line"><span class="mono">${r(n)}</span>${$e(n)}</div>`:""}`:"",s=t.docs?`<a class="docs" href="${r(t.docs)}" target="_blank" rel="noopener">${e}</a>`:"<span></span>";return`<div class="find"><span><span class="badge ${t.severity}">${t.severity}</span></span><div class="what"><span class="msg">${r(t.message)}</span>${a}</div>${s}</div>`}var we=(t,e)=>`<div class="meter" style="width:${Math.max(2,t/e*100)}%"></div>`,D=(t,e,n,a)=>`<button class="link" data-action="session-section" data-key="${r(e)}">${t.open.has(e)?a:n}</button>`,xe=(t,{token:e,queryId:n},a)=>`<a class="link" href="${r(`${t}/${e}#${n}`)}" data-action="go">${a}</a>`,$e=t=>`<button class="link" data-action="copy-text" data-copy="${r(t)}">Copy</button>`;function ht(t,e,n,a){switch(t.dataset.action){case"session-analyze":if(e.state&&"loading"in e.state)return!0;e.state={loading:!0};let s=e.abort=new AbortController;return a(),A(`${n}/api/stats/analysis`,{signal:s.signal}).then(i=>{s.signal.aborted||(e.abort=void 0,e.state="error"in i?i:{session:i.body},e.open=new Set,a())}),!0;case"session-cancel":return e.abort?.abort(),e.abort=void 0,e.state=void 0,a(),!0;case"session-section":{let i=t.dataset.key,o=new Set(e.open);return o.delete(i)||o.add(i),e.open=o,a(),!0}default:return!1}}var fn=[["queries","Queries"],["operations","Operations"],["timeline","Timeline"],["warnings","Warnings"],["request","Request"]];function mt(t){return`<div class="app">
    <aside class="side">
      <div class="brand-row">${z}Query Profiler<span class="spacer"></span>${j(t.theme)}</div>
      <nav class="switch">
        <a href="${r(t.base)}" data-action="go" class="${t.view==="requests"?"on":""}">Requests</a>
        <a href="${r(`${t.base}/stats`)}" data-action="go" class="${t.view==="stats"?"on":""}">Stats</a>
        <button type="button" class="clear" data-action="clear" title="Remove every stored request">Clear</button>
      </nav>
      <input class="filter" type="search" placeholder="Filter by path or status" aria-label="Filter requests" value="${r(t.filter)}">
      <nav class="list">${ye(t)}</nav>
    </aside>
    <main class="main page">${t.view==="stats"?$n(t):t.profile?xn(t,t.profile):'<div class="empty">No requests yet. Open a page of your app.</div>'}</main>
  </div>`}function mn(t,e){let n=new Set(t.map(o=>o.token)),a=t.filter(o=>!o.parentToken||!n.has(o.parentToken)),s=e.trim().toLowerCase(),i=o=>!s||o.request.url.toLowerCase().includes(s)||String(o.response?.status??"").startsWith(s);return a.map(o=>[o,t.filter(l=>l.parentToken===o.token).reverse()]).filter(([o,l])=>i(o)||l.some(i))}var gn=[["all","All"],["requests","Requests"],["tasks","Tasks"],["between","Between requests"]];function bn(t){let e=new Map([["all",t.list.length]]);for(let n of t.list)e.set(Q(n.kind),(e.get(Q(n.kind))??0)+1);return e.size<=2&&t.group==="all"?"":`<div class="groups">${gn.filter(([n])=>n==="all"||e.has(n)||t.group===n).map(([n,a])=>`<button type="button" class="chip${t.group===n?" on":""}" data-action="group" data-group="${n}">${a} <span class="paren">(</span>${e.get(n)??0}<span class="paren">)</span></button>`).join("")}</div>`}function ye(t){let e=t.group==="all"?t.list:t.list.filter(o=>Q(o.kind)===t.group),n=mn(e,t.filter),a=bn(t);if(!n.length)return`${a}<div class="empty">Nothing matches.</div>`;let s=(o,l)=>{let p=o.token===t.profile?.token&&t.view==="requests";return`<a href="${r(`${t.base}/${o.token}`)}" data-action="go" class="item${l?" child":""}${p?" on":""}">
      ${l?'<i class="node"></i>':""}${L(o)} <span class="mono">${r(o.request.url)}</span>
      <div class="sub">${E(o)?`${o.kind} \xB7 `:""}${o.received?"sent \xB7 ":""}${o.outcome==="running"?"running \xB7 ":""}${w(o.summary.queryCount,"query","queries")} \xB7 ${$(o.summary.dbTimeMs)}${o.warningCount?` \xB7 <i class="dot"></i>${w(o.warningCount,"warning")}`:""}</div>
    </a>`},i=o=>o.length?`<ul class="calls-tree">${o.map(l=>`<li>${s(l,!0)}</li>`).join("")}</ul>`:"";return a+n.map(([o,l])=>`<div class="group">${s(o,!1)}${i(l)}</div>`).join("")}function xn(t,e){let n=t.list.find(d=>d.token===e.parentToken),a=t.list.filter(d=>d.parentToken===e.token).reverse(),s=new Date(e.startedAt).toLocaleTimeString(),i={queries:e.queries.length,operations:e.operations.length,warnings:e.warnings.length},o=fn.map(([d,u])=>`<button class="tab${t.tab===d?" on":""}" data-action="tab" data-tab="${d}">${te(e,d,u)}${i[d]===void 0?"":` (${i[d]})`}</button>`).join(""),l=C(e),p=E(e)?`${r(e.request.method)} ${r(e.request.url)}${l?` \xB7 <span class="status tone-${M(e.response?.status)}">${l}</span>`:""}`:`${e.kind} ${r(e.request.url)}`,m=e.received?`sent by another process${e.outcome==="running"?", still running":""}: Explain plan works in its own panel`:E(e)?e.kind:"outside any request";return`<header class="head">
      <div>
        <h1>${p} \xB7 ${$(e.durationMs)}</h1>
        <div class="sub">token <span class="mono">${r(e.token)}</span> \xB7 ${r(s)} \xB7 ${m}${n?` \xB7 called from <a href="${r(`${t.base}/${n.token}`)}" data-action="go">${r(n.request.url)}</a>`:""}</div>
      </div>
      <a class="button" href="${r(`${t.base}/api/profiles/${e.token}`)}" download="ef-query-profiler-${r(e.token)}.json">Download JSON</a>
    </header>
    <div class="cards">
      <div class="card"><b>${e.summary.queryCount}</b>queries</div>
      <div class="card"><b>${$(e.summary.dbTimeMs)}</b>in the database</div>
      <div class="card"><b>${e.summary.operationCount}</b>operations</div>
      <div class="card${e.warnings.length?" warn":""}"><b>${e.warnings.length}</b>${e.warnings.length?`warnings: ${r([...new Set(e.warnings.map(d=>d.kind==="n+1"?"N+1":d.kind))].join(", "))}`:"warnings"}</div>
    </div>
    ${a.length?`<h2>Calls from this page</h2><div class="calls">${a.map(d=>`<a href="${r(`${t.base}/${d.token}`)}" data-action="go">${r(d.request.method)} ${r(d.request.url)} \xB7 ${w(d.summary.queryCount,"query","queries")}</a>`).join("")}</div>`:""}
    <div class="tabs">${o}</div>
    <div class="content">${ee(t,e,t.tab)}</div>`}function ft(t,e){return e.length?`<table><thead><tr><th>SQL</th><th>Runs</th><th>Slowest</th><th>Total</th><th></th></tr></thead><tbody>${e.map(n=>`<tr>
        <td><div class="sql mono clip">${r(n.sql)}</div></td>
        <td>${n.count}</td>
        <td class="dur">${$(n.maxMs)}</td>
        <td class="dur">${$(n.totalMs)}</td>
        <td class="origin"><a href="${r(`${t.base}/${n.token}`)}" data-action="go">profile</a></td>
      </tr>`).join("")}</tbody></table>`:'<div class="empty">No queries yet.</div>'}function $n(t){let{stats:e}=t;return e?`<header class="head"><div><h1>Stats</h1><div class="sub">Across the last ${I(e.kinds)}.</div></div></header>
    ${t.analyzes?ut(t.session,t.base,e.kinds):""}
    <h2>Slowest statements</h2>${ft(t,e.slowest)}
    <h2>Most repeated statements</h2>${ft(t,e.repeated)}
    ${e.models.length?`<h2>By model</h2><table><thead><tr><th>Model</th><th>Operations</th><th>Time</th></tr></thead><tbody>${e.models.map(n=>`<tr><td><b>${r(n.model)}</b></td><td>${n.operations}</td><td class="dur">${$(n.totalMs)}</td></tr>`).join("")}</tbody></table>`:""}
    <h2>By route</h2><table><thead><tr><th>Path</th><th>Requests</th><th>Queries</th><th>In the database</th><th>Warnings</th></tr></thead><tbody>${e.routes.map(n=>`<tr><td class="mono">${r(n.path)}</td><td>${n.requests}</td><td>${n.queries}</td><td class="dur">${$(n.dbTimeMs)}</td><td>${n.warnings}</td></tr>`).join("")}</tbody></table>`:'<div class="empty">Loading\u2026</div>'}var ke=100,vn=t=>{let e=t.filter(n=>!n.parentToken);return e.find(n=>n.kind!=="background")??e[0]},se=class extends HTMLElement{#n=this.attachShadow({mode:"open"});#d;#r=!1;#t={base:"/_profiler",root:"",editor:"vscode",expanded:new Set,analysis:N(),session:ve(),list:[],filter:"",group:"all",view:"requests",tab:"queries",theme:"dark",analyzes:!1};connectedCallback(){this.#t.base=this.dataset.base??this.#t.base,this.#t.editor=this.dataset.editor??this.#t.editor,this.#t.theme=_(this),this.dataset.theme=this.#t.theme,this.#n.addEventListener("click",this.#h),this.#n.addEventListener("input",this.#g),addEventListener("popstate",this.#l),this.#p()}disconnectedCallback(){this.#d?.(),removeEventListener("popstate",this.#l)}async#p(){let{base:e}=this.#t,[n,a]=await Promise.all([S(`${e}/api/meta`),S(`${e}/api/profiles?limit=${ke}`)]);this.#t.root=n?.root??"",this.#t.analyzes=n?.analysis===!0,this.#r=this.#t.analyzes||n?.findings===!0,this.#t.list=a??[],this.#d=G(`${e}/api/stream`,{onProfile:s=>this.#u([s]),onResume:()=>{S(`${e}/api/profiles?limit=${ke}`).then(s=>{this.#t.list=s??[],this.#c()})},onClear:()=>this.#s()}),await this.#e()}#u(e){this.#t.list=B(e,this.#t.list,ke),this.#c()}#s(){let e=this.#t;e.list=[],e.profile=void 0,e.session=ve(),e.view==="stats"?this.#e():(history.replaceState(null,"",e.base),this.#a())}#l=()=>{this.#e()};async#e(){let e=this.#t,n=location.pathname.slice(e.base.length).replace(/^\//,"");if(e.view=n==="stats"?"stats":"requests",e.view==="stats")e.stats=await S(`${e.base}/api/stats`);else{let s=/^[0-9a-f]{6}$/.test(n)?n:vn(e.list)?.token;e.profile=s?await S(`${e.base}/api/profiles/${s}`):void 0,e.expanded=new Set;let i=N();e.analysis=i,e.profile&&this.#r&&K(e.base,e.profile.token).then(o=>{i.findings=o,this.#a()})}let a=e.view==="requests"&&e.profile&&this.#f(e.profile);this.#a(),a&&this.#n.querySelector(`[data-action="expand"][data-id="${a}"]`)?.scrollIntoView({block:"center"})}#f(e){let n=/^#(q_\d+)$/.exec(location.hash)?.[1],a=n&&ge(e).find(i=>i.queries.some(o=>o.id===n)),s=a?a.queries[0]?.id:void 0;if(s)return this.#t.tab="queries",pe(this.#t.analysis,this.#i(),s,()=>this.#a()),s}#i(){let e=this.#t;return{base:e.base,token:e.profile?.token,expand:(n,a)=>{let s=new Set(e.expanded);a?s.add(n):s.delete(n),e.expanded=s},toQueries:()=>e.tab="queries"}}#m(e){history.pushState(null,"",e),this.#e()}#h=e=>{let n=e.target.closest("[data-action]");if(!n)return;let a=this.#t;if(!W(n,a.analysis,this.#i(),()=>this.#a())&&!ht(n,a.session,a.base,()=>this.#a())){switch(n.dataset.action){case"go":{let s=e;if(s.metaKey||s.ctrlKey||s.shiftKey||s.button!==0)return;e.preventDefault(),this.#m(n.getAttribute("href"));return}case"tab":a.tab=n.dataset.tab;break;case"group":a.group=n.dataset.group;break;case"clear":U(a.base).then(s=>s&&this.#s());return;case"theme":{let s=X(n);s&&(J(this,s),a.theme=s);break}case"expand":{let s=n.dataset.id,i=new Set(a.expanded);i.delete(s)||i.add(s),a.expanded=i;break}case"copy":{let s=a.profile?.queries.find(i=>i.id===n.dataset.id);s&&navigator.clipboard.writeText(P(F(s))).then(()=>n.textContent="Copied");return}default:return}this.#a()}};#g=e=>{let n=e.target;n.classList.contains("filter")&&(this.#t.filter=n.value,this.#c())};#c(){let e=this.#n.querySelector(".list");e&&(e.innerHTML=ye(this.#t))}#a(){this.#n.innerHTML=`<style>${Ge}</style>${mt(this.#t)}`}};var gt="query-profiler-toolbar",bt="query-profiler-page";customElements.get(gt)||customElements.define(gt,ne);customElements.get(bt)||customElements.define(bt,se);export{bt as PAGE_TAG,se as ProfilerPage,ne as ProfilerToolbar,gt as TAG};
