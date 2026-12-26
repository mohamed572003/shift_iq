using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ShiftIQ.API.Controllers;

[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ApiHomeController : ControllerBase
{
    // Liveness only. No database query or infrastructure details.
    [HttpGet("/health")]
    public IActionResult Health() => Ok(new { status = "ok" });

    [HttpGet("/")]
    public IActionResult Index()
    {
        Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; " +
            "connect-src 'self'; img-src data:; base-uri 'none'; frame-ancestors 'none'";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Content(PageHtml, "text/html; charset=utf-8");
    }

    private const string PageHtml = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="theme-color" content="#080f1b">
<title>ShiftIQ API · Service status</title>
<link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Crect width='32' height='32' rx='9' fill='%2356efd1'/%3E%3Cpath d='M16 6V16L23 20' fill='none' stroke='%230c2230' stroke-width='4'/%3E%3C/svg%3E">
<style>
*{box-sizing:border-box}
:root{color-scheme:dark;--mint:#60f3ce;--line:#243143;--soft:#a5b8cb}
body{margin:0;background:#080f1b;color:#f5f9ff;font:16px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif}
.wrap{width:min(1120px,89%);margin:auto;min-height:100svh;display:flex;flex-direction:column}
header,footer,nav,.brand,.line,.actions,.status,.base,.check,a,button{display:flex;align-items:center}
header,footer,.line{justify-content:space-between}
header{padding:24px 0;border-bottom:1px solid var(--line)}
.brand{font-size:24px;letter-spacing:-1px;font-weight:750;gap:10px}
nav{gap:28px}a,button{gap:9px;color:inherit;text-decoration:none;font:inherit;font-weight:600;cursor:pointer}
nav a,footer a{color:#bfcede;font-size:14px}
a:hover,button:hover{color:var(--mint)}
:focus-visible{outline:3px solid #a3eaff;outline-offset:5px}
button{background:transparent;border:none;padding:0}
svg{flex:none}main{margin:auto 0}
.hero{position:relative;isolation:isolate;padding:clamp(54px,10vh,123px) 0}
.art{position:absolute;inset:0 -5% 0 auto;width:57%;height:100%;z-index:-1}
.status{gap:10px;font-size:13px;font-weight:650;letter-spacing:.02em;color:var(--state,var(--soft))}
.status:before{content:"";width:8px;height:8px;border-radius:50%;margin-left:4px;background:currentColor;box-shadow:0 0 0 5px color-mix(in srgb,currentColor 12%,transparent),0 0 19px currentColor}
h1{font-size:clamp(62px,7vw,100px);letter-spacing:-.068em;line-height:1.07;margin:18px 0;font-weight:740}
h1 span{color:var(--mint)}
p{color:var(--soft);font-size:clamp(17px,1.5vw,20px);max-width:455px;margin:0;line-height:1.6}
.actions{gap:24px;margin-top:32px;font-size:15px}
.cta{background:var(--mint);color:#062424;box-shadow:0 6px 32px #36efcd14;padding:14px 22px;border-radius:10px;font-weight:700}
.cta:hover{background:#9affe7;color:#081825}
.base{gap:12px;margin-top:25px;font-size:14px;color:#b3c7d9}
code{font-family:Consolas,monospace;user-select:all}
.base button{padding:6px;color:#95adbf}.base button:hover{color:var(--mint)}
#copied{font-size:12px;color:var(--mint)}
.line{border:1px solid #29394b;border-radius:16px;background:linear-gradient(115deg,#101e2f,#0d1726);padding:24px 32px;gap:16px}
dt{font-size:12px;color:var(--soft);font-weight:500;margin-bottom:7px}
dl,dd{margin:0}dd{font-weight:600;font-size:16px;font-variant-numeric:tabular-nums}
.method{display:inline-block;padding:2px 7px;border-radius:5px;background:#143d38;color:var(--mint);font:bold 12px/1.6 monospace;margin-right:8px}
.check{color:#dce9fa;border:1px solid #394b60;border-radius:9px;padding:10px 16px;font-size:14px}
.check:hover{border-color:var(--mint)}.check:disabled{opacity:.6}
footer{font-size:13px;color:#91a6ba;padding:32px 0;gap:12px}
footer a{font-size:13px}footer span{letter-spacing:.02em}
@media(max-width:850px){.art{width:48%}p{max-width:50%}.line{padding:20px}.actions{gap:15px}}
@media(max-width:700px){
header{padding:17px 0}.brand{font-size:21px}nav{gap:15px}nav a{font-size:13px}
.hero{padding:24px 0 32px;text-align:center}.art{position:relative;inset:auto;display:block;height:192px;width:100%;margin:0 auto 12px}
.status,.actions,.base{justify-content:center}h1{font-size:clamp(44px,12vw,68px);margin:12px 0}
p{max-width:400px;font-size:16px;margin:auto}.actions{margin-top:22px}.cta{padding:13px 18px}
.base{font-size:clamp(11px,3.5vw,14px);gap:6px;margin-top:14px;position:relative}#copied{position:absolute;top:100%}
.line{display:grid;grid-template-columns:1fr 1fr;padding:18px;gap:22px 12px}
dd{font-size:14px}.check{justify-content:center;padding:10px 5px;font-size:13px}
footer{padding:24px 0;flex-wrap:wrap}footer,footer a{font-size:12px}
}
</style>
</head>
<body>
<div class="wrap">
<header>
<div class="brand"><svg width="34" height="34" viewBox="0 0 36 36" aria-hidden="true"><path fill="#60f3ce" d="M1 17 12 3h23L24 17H13l5-7h-3L9 17Z"/><path fill="#52bcff" d="M35 19 24 33H1l11-14h11l-5 7h3l6-7Z"/></svg>ShiftIQ</div>
<nav><a href="https://github.com/mohamed572003/shift_iq/blob/main/docs/ShiftIQ-Week6-API.md">API reference</a>
<a href="https://github.com/mohamed572003/shift_iq">GitHub <svg width="15" height="15" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M3 13 13 3M4 3h9v9"/></svg></a></nav>
</header>
<main>
<section class="hero">
<svg class="art" viewBox="0 0 610 460" aria-hidden="true">
<defs>
<radialGradient id="halo"><stop stop-color="#167076" stop-opacity=".48"/><stop offset="1" stop-color="#102b48" stop-opacity="0"/></radialGradient>
<linearGradient id="arc" x1="0" y1="1" x2=".9" y2=".1"><stop stop-color="#479afb"/><stop offset="1" stop-color="#60f3ce"/></linearGradient>
<linearGradient id="wave"><stop stop-color="#358ff0" stop-opacity="0"/><stop offset=".28" stop-color="#438cf0"/><stop offset=".73" stop-color="#3ce7cd"/><stop offset="1" stop-color="#60f3ce" stop-opacity="0"/></linearGradient>
<filter id="glow" x="-100%" y="-100%" width="300%" height="300%"><feGaussianBlur stdDeviation="5"/></filter>
</defs>
<ellipse cx="321" cy="230" rx="300" ry="230" fill="url(#halo)"/>
<g id="waves" stroke="url(#wave)" fill="none" stroke-width=".85" opacity=".48"></g>
<g transform="translate(320 230)" fill="none">
<circle r="204" stroke="#3f91ab" opacity=".38" stroke-dasharray="2 8"/>
<circle r="176" stroke="#25465e"/>
<circle r="145" fill="#0b1928" fill-opacity=".96" stroke="#25485a" stroke-width="2"/>
<path d="M-139 41A145 145 0 1 1 141 -34" stroke="url(#arc)" stroke-width="5" stroke-linecap="round"/>
<circle r="116" stroke="#1d394b"/>
<g id="ticks"></g>
<path d="M0 -78V0l57 33" stroke="#60f3ce" stroke-width="12" filter="url(#glow)" opacity=".45"/>
<path d="M0 -78V0l57 33" stroke="#8af9df" stroke-width="9" stroke-linecap="round" stroke-linejoin="round"/>
<circle r="11" fill="#0a1b2d" stroke="#adffed" stroke-width="5"/>
<g fill="#60f3ce"><circle cx="141" cy="-34" r="14" filter="url(#glow)"/><circle cx="141" cy="-34" r="6" fill="white"/><circle cx="-106" cy="-140" r="5"/><circle cx="166" cy="58" r="4"/><circle cx="-178" cy="100" r="5" fill="#4bb1ff"/></g>
<g transform="translate(108 104)"><circle r="41" fill="#0c2631" stroke="#5ff2ca" stroke-width="2"/><path d="M-17 0l12 12 23-25" stroke="#60f3ce" stroke-width="7" stroke-linecap="round" stroke-linejoin="round"/></g>
</g></svg>
<div id="status" class="status" role="status">Checking API…</div>
<h1>Shift<span>IQ</span> API</h1>
<p>Manage shifts, track attendance and access workforce reports with the ShiftIQ API.</p>
<div class="actions"><a class="cta" href="https://github.com/mohamed572003/shift_iq/blob/main/docs/Backend-API.md">View documentation <svg width="18" height="18" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="2"><path d="M2 10h15M11 4l6 6-6 6"/></svg></a></div>
<div class="base"><code id="base"></code><button id="copy" title="Copy base URL" aria-label="Copy base URL"><svg width="17" height="17" fill="none" stroke="currentColor" stroke-width="1.5" viewBox="0 0 18 18"><rect x="6" y="6" width="10" height="10" rx="2"/><path d="M3 12H2V2H12V3"/></svg></button><span id="copied" role="status"></span></div>
</section>
<section class="line" aria-label="API response check">
<dl><dt>Health endpoint</dt><dd><a href="/health"><span class="method">GET</span><code>/health</code></a></dd></dl>
<dl><dt>Response time</dt><dd id="time">—</dd></dl>
<dl><dt>Last checked</dt><dd id="last">—</dd></dl>
<button id="refresh" class="check"><svg width="16" height="16" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M17 9a7 7 0 1 0-1 5M17 3v6h-6"/></svg>Check again</button>
</section>
</main>
<footer><span>ShiftIQ · Workforce Management</span><a href="https://github.com/mohamed572003/shift_iq/issues">Report an issue ↗</a></footer>
</div>
<script>
const el = id => document.getElementById(id);
function path(id, attrs) {
  const p = document.createElementNS('http://www.w3.org/2000/svg','path');
  for(const [k,v] of Object.entries(attrs)) p.setAttribute(k,v);
  el(id).append(p);
}
for(let i=0;i<32;i++) path('waves',{d:'M0 '+(236+i*4)+' C160 '+(80+i*6)+' 183 '+(415-i*5)+' 305 227 S500 '+(50+i*8)+' 610 '+(190+i*3)});
for(let i=0;i<60;i++) path('ticks',{d:i%5?'M0 -126v4':'M0 -131v12',transform:'rotate('+i*6+')',stroke:i%5?'#355369':'#8eb6c3','stroke-width':i%5?1:3});
el('base').textContent=location.origin;
el('copy').onclick=async()=>{
  try {await navigator.clipboard.writeText(location.origin);el('copied').textContent='Copied!';}
  catch {el('copied').textContent='Select URL to copy';}
  setTimeout(()=>el('copied').textContent='',2200);
};
async function check(){
  el('refresh').disabled=true;
  el('status').textContent='Checking API…';
  const start=performance.now(), c=new AbortController(), timeout=setTimeout(()=>c.abort(),10000);
  let ok=false;
  try {
    const res=await fetch('/health',{cache:'no-store',credentials:'omit',signal:c.signal});
    ok=res.ok && (await res.json()).status==='ok';
  } catch {}
  clearTimeout(timeout);
  el('time').textContent=ok?Math.max(1,Math.round(performance.now()-start))+' ms':'—';
  el('last').textContent=new Date().toLocaleTimeString('en-GB',{hour12:false});
  el('status').textContent=ok?'API online':'API check failed';
  el('status').style.setProperty('--state',ok?'#60f3ce':'#ffab95');
  el('refresh').disabled=false;
}
el('refresh').onclick=check;
check();
</script>
</body>
</html>
""";
}
