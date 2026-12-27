/* RESET 2.0 website: everything you can touch on the page. Needs account.js (RFB) before it, motion.js after it. */
"use strict";
const reduce = matchMedia("(prefers-reduced-motion: reduce)").matches;
const $ = id => document.getElementById(id), $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = s => String(s == null ? "" : s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const clampN = (v, a, b) => Math.min(b, Math.max(a, v));
const store = { get(k) { try { return localStorage.getItem(k); } catch { return null; } }, set(k, v) { try { localStorage.setItem(k, v); } catch {} } };
let LANG = "en";
const T = (en, de) => LANG === "de" ? de : en;
const L = o => typeof o === "string" ? o : (o[LANG] || o.en);
const num = (v, d) => v.toLocaleString(LANG === "de" ? "de-DE" : "en-US", { minimumFractionDigits: d || 0, maximumFractionDigits: d || 0 });
const seen = (el, f, o) => new IntersectionObserver(es => es.forEach(e => f(e.isIntersecting)), o || {}).observe(el);

// ================= language: English in the markup, German beside it in data-de =================
const tNodes = $$("[data-de]").map(n => ({ n, en: n.innerHTML, de: n.dataset.de }));
const painters = [];
function setLang(l) {
  LANG = l; document.documentElement.lang = l;
  for (const t of tNodes) t.n.innerHTML = l === "de" ? t.de : t.en;
  $$(".lang button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.lang === l)));
  store.set("rfb-lang", l);
  painters.forEach(f => f());
}
$$(".lang button").forEach(b => b.addEventListener("click", () => { if (b.dataset.lang !== LANG) flood(() => setLang(b.dataset.lang)); }));

// the app's page change: the blade widens until everything is red, then the new page is behind it
let flooding = false;
function flood(mid) {
  const f = $("flood");
  if (reduce || !f.animate || flooding) { mid(); return; }
  flooding = true;
  const s = innerHeight * .25, w = innerWidth, p = (a, b) => `polygon(${a + s}px 0, ${b + s}px 0, ${b}px 100%, ${a}px 100%)`;
  f.animate([{ clipPath: p(-s - 40, -s) }, { clipPath: p(-s - 40, w + 10) }], { duration: 340, easing: "cubic-bezier(.7,0,.3,1)", fill: "forwards" }).onfinish = () => {
    mid();
    f.animate([{ clipPath: p(-s - 40, w + 10) }, { clipPath: p(w + 10, w + 20) }], { duration: 460, delay: 60, easing: "cubic-bezier(.6,0,.15,1)", fill: "forwards" }).onfinish = () => { flooding = false; };
  };
}
// moving between pages: deck.js

// ================= header, reveal =================
const hdr = $("hdr"), burger = hdr.querySelector(".burger");
burger.addEventListener("click", () => burger.setAttribute("aria-expanded", String(hdr.classList.toggle("open"))));
$$(".mnav a").forEach(a => a.addEventListener("click", () => { hdr.classList.remove("open"); burger.setAttribute("aria-expanded", "false"); }));
const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add("in"); io.unobserve(e.target); } }), { rootMargin: "0px 0px -8% 0px" });
$$(".mv").forEach(n => io.observe(n));

// ================= drawn worlds: our own pictures, no publisher's covers =================
const WORLDS = [
  { name: "Neon Rally", kind: "road", c: ["#2a0510", "#e8121f", "#ffb45c"], fb: "2x", col: 60 },
  { name: "Ash Valley", kind: "hills", c: ["#3b1a12", "#c4562c", "#ffd9a0"], fb: "Auto", col: 55 },
  { name: "Deep Signal", kind: "sea", c: ["#021a2b", "#0c6b8f", "#a8f0ff"], fb: "3x", col: 65 },
  { name: "Iron Choir", kind: "city", c: ["#17131f", "#594a78", "#ff5a4a"], fb: "2x", col: 50 },
  { name: "Last Orbit", kind: "planet", c: ["#060812", "#3a4ea0", "#f3e6c8"], fb: "Auto", col: 58 },
  { name: "Moss King", kind: "wood", c: ["#06170f", "#1d6b43", "#d9f06a"], fb: T("Off", "Aus"), col: 50 }
];
const rnd = s => () => (s = Math.imul(s ^ (s >>> 15), 2246822519) + 0x9e3779b9 | 0, ((s ^ (s >>> 13)) >>> 0) / 4294967296);
function paintWorld(cv, w, W, H, focus) {
  cv.width = W; cv.height = H;
  const g = cv.getContext("2d"), r = rnd(w.name.length * 7919 + w.name.charCodeAt(0)), [a, b, c] = w.c, fx = W * (focus == null ? .68 : focus), S = Math.min(W * 1.3, H);
  const sky = g.createLinearGradient(0, 0, 0, H); sky.addColorStop(0, a); sky.addColorStop(.62, b); sky.addColorStop(1, a); g.fillStyle = sky; g.fillRect(0, 0, W, H);
  const glow = (x, y, R, col, al) => { const q = g.createRadialGradient(x, y, 0, x, y, R); q.addColorStop(0, col); q.addColorStop(1, "transparent"); g.globalAlpha = al; g.fillStyle = q; g.fillRect(0, 0, W, H); g.globalAlpha = 1; };
  const disc = (x, y, R, col) => { g.fillStyle = col; g.beginPath(); g.arc(x, y, R, 0, 7); g.fill(); };
  const ridge = (y, amp, col, step) => { g.fillStyle = col; g.beginPath(); g.moveTo(0, H); let h = r() * amp; for (let x = 0; x <= W + step; x += step) { h = h * .55 + r() * amp * .6; g.lineTo(x, y - h); } g.lineTo(W, H); g.fill(); };
  if (w.kind === "road") {
    const hz = H * .56; glow(fx, hz, S * .8, c, .75); disc(fx, hz - S * .12, S * .25, c); g.fillStyle = b; for (let i = 0; i < 6; i++) g.fillRect(fx - S * .3, hz - S * .1 + i * S * .035, S * .6, S * .008 * (i + 1));
    ridge(hz + 2, H * .1, a, W / 26); g.fillStyle = "#0a0206"; g.fillRect(0, hz, W, H); g.strokeStyle = b; g.lineWidth = Math.max(1, S / 300);
    for (let i = -14; i <= 14; i++) { g.beginPath(); g.moveTo(fx + i * S * .03, hz); g.lineTo(fx + i * S * .5, H); g.stroke(); } for (let i = 1; i < 12; i++) { const y = hz + (H - hz) * Math.pow(i / 12, 2.2); g.beginPath(); g.moveTo(0, y); g.lineTo(W, y); g.stroke(); }
    g.fillStyle = "#050103"; g.beginPath(); const u = S * .13, y = H * .8; g.moveTo(fx - u * 1.5, y); g.lineTo(fx - u, y - u * .75); g.lineTo(fx + u, y - u * .75); g.lineTo(fx + u * 1.5, y); g.lineTo(fx + u * 1.4, y + u * .7); g.lineTo(fx - u * 1.4, y + u * .7); g.fill(); g.fillStyle = "#ff3242"; g.fillRect(fx - u * 1.3, y + u * .1, u * .8, u * .16); g.fillRect(fx + u * .5, y + u * .1, u * .8, u * .16);
  } else if (w.kind === "hills") {
    glow(fx, H * .36, S, c, .9); disc(fx, H * .34, S * .11, c); ["#9b4526", "#6d2c1b", "#421a12", "#1c0b08"].forEach((col, i) => ridge(H * (.56 + i * .13), H * (.24 - i * .03), col, W / (22 - i * 4)));
    g.fillStyle = "#080303"; const y = H * .82, u = S * .05; g.beginPath(); g.moveTo(fx - u * .5, y + u * 3); g.lineTo(fx - u * .4, y); g.lineTo(fx - u * .15, y - u * .9); g.lineTo(fx + u * .3, y - u * .8); g.lineTo(fx + u * .9, y + u * 3); g.fill(); g.fillRect(fx + u * .55, y - u * 1.8, u * .1, u * 5);
  } else if (w.kind === "sea") {
    glow(fx, 0, H * 1.1, c, .6); g.strokeStyle = c; for (let i = 1; i < 9; i++) { g.globalAlpha = .5 / i + .05; g.lineWidth = S / 120; g.beginPath(); g.arc(fx, H * .6, i * S * .09, 0, 7); g.stroke(); } g.globalAlpha = 1; glow(fx, H * .6, S * .3, "#ff3242", .9); disc(fx, H * .6, S * .03, "#fff");
    ridge(H * .9, H * .2, "#010d16", W / 18); g.fillStyle = "#010d16"; g.beginPath(); g.ellipse(fx - S * .3, H * .42, S * .2, S * .045, -.08, 0, 7); g.fill(); g.fillRect(fx - S * .33, H * .42 - S * .09, S * .06, S * .09);
  } else if (w.kind === "city") {
    glow(fx, H * .5, S, c, .65); for (let k = 0; k < 3; k++) { let x = -20; while (x < W) { const bw = W * (.025 + r() * .05) * (1 + k * .3), bh = H * (.3 + r() * .5) * (1 - k * .16); g.fillStyle = ["#3f3356", "#251d36", "#0b0812"][k]; g.fillRect(x, H - bh, bw, bh); if (k) { g.fillStyle = c; for (let i = 0; i < bh / (S * .04); i++) if (r() > .78) g.fillRect(x + bw * .2 + r() * bw * .5, H - bh + i * S * .04 + S * .02, S * .012, S * .014); } x += bw + r() * W * .02; } }
    g.fillStyle = "#050309"; g.fillRect(fx - S * .06, H * .08, S * .12, H); g.fillStyle = c; g.fillRect(fx - S * .008, H * .12, S * .016, H * .5);
  } else if (w.kind === "planet") {
    for (let i = 0; i < 160; i++) { g.globalAlpha = r(); disc(r() * W, r() * H, r() * S * .003 + .4, "#fff"); } g.globalAlpha = 1; const R = S * .36, y = H * .46, q = g.createRadialGradient(fx - R * .5, y - R * .5, R * .1, fx, y, R); q.addColorStop(0, c); q.addColorStop(.45, b); q.addColorStop(1, "#05060f"); g.fillStyle = q; g.beginPath(); g.arc(fx, y, R, 0, 7); g.fill();
    g.strokeStyle = c; g.lineWidth = S * .018; g.globalAlpha = .8; g.beginPath(); g.ellipse(fx, y, R * 1.7, R * .32, -.24, -.35, 3.5); g.stroke(); g.globalAlpha = 1; g.fillStyle = "#e8121f"; g.beginPath(); g.moveTo(fx - R * 1.1, H * .82); g.lineTo(fx - R * .7, H * .75); g.lineTo(fx - R * .78, H * .84); g.fill();
  } else {
    glow(fx, H * .34, S * .8, c, .85); for (let k = 0; k < 3; k++) for (let i = 0; i < 9 - k; i++) { const x = r() * W, tw = S * (.02 + k * .025); g.fillStyle = ["#175235", "#0c301f", "#04130c"][k]; g.beginPath(); g.moveTo(x - tw, H); g.lineTo(x - tw * .4, 0); g.lineTo(x + tw * .4, 0); g.lineTo(x + tw * 1.2, H); g.fill(); }
    ridge(H * .92, H * .1, "#020a06", W / 30); g.fillStyle = "#020a06"; const u = S * .09, y = H * .72; g.beginPath(); g.arc(fx, y, u, Math.PI, 0); g.lineTo(fx + u * 1.5, H); g.lineTo(fx - u * 1.5, H); g.fill(); for (let i = -2; i <= 2; i++) { g.beginPath(); g.moveTo(fx + i * u * .38 - u * .16, y - u * .7); g.lineTo(fx + i * u * .5, y - u * 1.7); g.lineTo(fx + i * u * .38 + u * .16, y - u * .7); g.fill(); } disc(fx - u * .35, y - u * .1, u * .1, c); disc(fx + u * .35, y - u * .1, u * .1, c);
  }
}

// ================= the Gaming Center, playable =================
(function () {
  const tv = $("tv"), box = $("tvIn"), fb = ["Off", "2x", "3x", "Auto"], SND = {};
  let i = 0, mode = "home", row = 0, vol = 60, sound = false, busy = false, vis = false, pad = false, played = false;
  const fbName = v => v === "Off" || v === "Aus" ? T("Off", "Aus") : v, st = WORLDS.map(w => ({ fb: w.fb === "Aus" ? "Off" : w.fb, col: w.col }));
  const say = n => { if (!sound) return; const a = SND[n] || (SND[n] = new Audio("assets/center/" + n + ".mp3")); a.currentTime = 0; a.volume = .6; a.play().catch(() => {}); };
  const K = .2493;
  box.innerHTML = `<div class="a" id="tvArt" style="inset:0"></div><div class="a" style="inset:0;background:linear-gradient(90deg,rgba(5,5,5,.94) 4%,rgba(5,5,5,.45) 46%,transparent 70%),linear-gradient(transparent 45%,rgba(5,5,5,.92) 88%)"></div>
   <div id="tvHome" class="a" style="inset:0"><div class="a" style="left:90px;top:56px;font:900 italic 44px/1 var(--display);text-transform:uppercase">Gaming Center</div><div class="a" id="tvClock" style="right:90px;top:52px;font:900 italic 52px/1 var(--display)"></div>
   <div class="n" id="tvName" style="left:84px;bottom:585px;position:absolute"></div><div class="a" id="tvInfo" style="left:92px;top:508px;font-weight:600;font-size:30px"></div><div id="tvRow"></div></div>
   <div id="tvRun" class="a" style="inset:0;display:none"><div class="a" style="right:60px;top:50px;background:rgba(5,5,5,.8);padding:14px 26px;font-weight:600"><b style="font:900 italic 46px/1 var(--display)" id="tvFps"></b> FPS</div></div>
   <div id="tvSide" class="a" style="inset:0;transition:transform .42s var(--out),opacity .2s;transform:translateX(-1400px)"><div class="a" style="left:-300px;top:0;width:1080px;height:1080px;background:rgba(5,5,5,.95);transform:skewX(-14deg);transform-origin:0 100%"></div><div class="a" style="left:780px;top:0;width:26px;height:1080px;background:var(--accent);transform:skewX(-14deg);transform-origin:0 100%"></div><div id="tvRows"></div></div>
   <div id="tvMenu" class="a" style="inset:0;background:var(--accent);clip-path:polygon(0 0,0 0,0 0,0 0)"></div><div class="keys a" id="tvKeys" style="left:90px;bottom:30px;z-index:5"></div>
   <div id="tvFlood" class="a" style="inset:0;background:var(--accent);z-index:6;clip-path:polygon(0 0,0 0,0 0,0 0);display:grid;place-items:center;font:900 italic 230px/1 var(--display);text-transform:uppercase;text-align:center"></div>`;
  const art = $("tvArt"), side = $("tvSide"), rows = $("tvRows"), menu = $("tvMenu"), run = $("tvRun"), home = $("tvHome"), fl = $("tvFlood");
  const big = WORLDS.map(() => null), poly = (a, b) => `polygon(${a + 270}px 0,${b + 270}px 0,${b}px 1080px,${a}px 1080px)`;
  function fit() { box.style.transform = `scale(${tv.clientWidth / 1920})`; }
  new ResizeObserver(fit).observe(tv); fit();
  $("tvRow").innerHTML = WORLDS.map((w, n) => `<div class="tile a" data-n="${n}" style="top:664px"><canvas></canvas><b>${esc(w.name)}</b></div>`).join("");
  const tiles = $$(".tile", box); tiles.forEach((t, n) => paintWorld(t.querySelector("canvas"), WORLDS[n], 200, 300, .5));
  function picture(n, anim) {
    if (!big[n]) { big[n] = document.createElement("canvas"); paintWorld(big[n], WORLDS[n], 1600, 900, .7); big[n].style.cssText = "position:absolute;inset:0;width:100%;height:100%"; }
    const c = big[n], old = [...art.children].filter(x => x !== c); art.appendChild(c);
    if (!anim || reduce) { c.style.clipPath = "none"; old.forEach(x => x.remove()); return; }
    const right = anim > 0, k = document.createElement("div"); k.style.cssText = "position:absolute;left:0;bottom:0;width:60px;height:100%;background:var(--accent);transform-origin:0 100%"; art.appendChild(k);
    c.animate([{ clipPath: right ? poly(1950, 1950) : poly(-300, -300) }, { clipPath: right ? poly(-300, 1950) : poly(-300, 1950) }], { duration: 520, easing: "cubic-bezier(.42,0,.12,1)" });
    k.animate([{ transform: `translateX(${right ? 1950 : -330}px) skewX(-14deg)` }, { transform: `translateX(${right ? -360 : 1950}px) skewX(-14deg)` }], { duration: 520, easing: "cubic-bezier(.42,0,.12,1)" }).onfinish = () => { k.remove(); [...art.children].forEach(x => { if (x !== big[i]) x.remove(); }); };
  }
  const info = () => { const s = st[i]; $("tvInfo").textContent = `FrameBoost ${fbName(s.fb)}   ·   ${T("Colour", "Bildfarbe")} ${s.col}`; };
  function draw() {
    tiles.forEach((t, n) => { const on = n === i; t.style.left = 90 + n * 216 + (n > i ? 56 : 0) + "px"; t.style.transform = on ? "scale(1.22)" : "none"; t.style.outline = on ? "5px solid #fff" : "0"; });
    const nm = $("tvName"); nm.textContent = WORLDS[i].name; info(); keys();
  }
  const R = () => mode === "panel" ? [["FrameBoost", fbName(st[i].fb)], [T("Colour", "Bildfarbe"), st[i].col], [T("Volume", "Lautstärke"), vol + " %"], [T("Start", "Starten"), ""]] : [["FrameBoost", fbName(st[i].fb)], [T("Volume", "Lautstärke"), vol + " %"], [T("Back to game", "Weiter spielen"), ""], [T("To the Center", "Zum Center"), ""]];
  function sideDraw() {
    const y0 = mode === "panel" ? 420 : 360;
    rows.innerHTML = `<div class="a" style="left:330px;top:120px;font:900 italic 100px/.9 var(--display);text-transform:uppercase;white-space:nowrap">${mode === "panel" ? T("Set up", "Anpassen") : T("Paused", "Pause")}</div>` + R().map((r, n) => { const y = y0 + n * 100, x = (1080 - y - 86) * K - 40; return `<div class="qrow a ${n === row ? "on" : ""}" data-r="${n}" style="top:${y}px;left:${x}px;width:740px">${r[0]}${r[1] !== "" ? `<small>‹ ${r[1]} ›</small>` : ""}</div>`; }).join("");
    keys();
  }
  const M = () => [T("Back", "Zurück"), T("Sleep", "Energie sparen"), T("Shut down", "Herunterfahren"), T("To the desktop", "Zum Desktop")];
  function menuDraw(txt) { menu.innerHTML = M().map((m, n) => `<div class="mrow a ${n === row ? "on" : ""}" data-m="${n}" style="top:${230 + n * 150}px;left:${330 - n * 37}px">${m}</div>`).join("") + (txt ? `<div class="a" style="right:90px;bottom:100px;font-weight:600;font-size:32px">${txt}</div>` : ""); keys(); }
  function keys() {
    const k = (a, b, act) => `<span data-act="${act}"><kbd>${a}</kbd>${b}</span>`, A = pad ? "A" : "Enter", B = pad ? "B" : "Esc", Y = pad ? "Y" : "Y";
    $("tvKeys").innerHTML = mode === "home" ? k(A, T("Start", "Starten"), "ok") + k(Y, T("Set up", "Anpassen"), "y") + k(pad ? "☰" : "Esc", T("Menu", "Menü"), "menu") : mode === "game" ? k(pad ? "⧉ ☰" : "Esc", T("Quick menu", "Schnellmenü"), "menu") : k(A, T("Select", "Auswählen"), "ok") + k(B, T("Back", "Zurück"), "back");
    $("padSay").innerHTML = pad ? `<span class="padlive">${T("Your controller is connected. Go ahead.", "Dein Controller ist verbunden. Leg los.")}</span>` : T("Click it, then use the arrow keys, Enter, Y and Esc. Or plug in a controller and press a button.", "Klick hinein und nimm Pfeiltasten, Enter, Y und Esc. Oder schließ einen Controller an und drück eine Taste.");
    $("tvSound").textContent = sound ? T("Sound on", "Ton ist an") : T("Turn sound on", "Ton einschalten");
  }
  function tvFlood(txt, mid, hold) {
    busy = true; fl.innerHTML = txt; const p = (a, b) => poly(a, b);
    if (reduce) { mid(); busy = false; return; }
    fl.animate([{ clipPath: p(-300, -270) }, { clipPath: p(-300, 1930) }], { duration: 380, easing: "cubic-bezier(.7,0,.3,1)", fill: "forwards" }).onfinish = () => { mid(); fl.animate([{ clipPath: p(-300, 1930) }, { clipPath: p(1930, 1940) }], { duration: 520, delay: hold, easing: "cubic-bezier(.6,0,.15,1)", fill: "forwards" }).onfinish = () => { busy = false; }; };
  }
  function set(m) {
    mode = m; row = 0; const s = m === "panel" || m === "quick";
    side.style.transform = s ? "none" : "translateX(-1400px)"; if (s) sideDraw();
    if (m === "menu") { menuDraw(); menu.animate([{ clipPath: poly(-300, -270) }, { clipPath: poly(-300, 1930) }], { duration: reduce ? 1 : 360, easing: "cubic-bezier(.7,0,.2,1)", fill: "forwards" }); } else if (menu.dataset.on) menu.animate([{ clipPath: poly(-300, 1930) }, { clipPath: poly(-300, -270) }], { duration: reduce ? 1 : 280, easing: "cubic-bezier(.7,0,.2,1)", fill: "forwards" });
    menu.dataset.on = m === "menu" ? "1" : ""; home.style.opacity = m === "panel" ? "0" : "1"; keys();
  }
  function start() { say("start"); tvFlood(WORLDS[i].name, () => { home.style.display = "none"; run.style.display = ""; set("game"); }, 500); }
  function center() { say("menue"); tvFlood("Gaming Center", () => { home.style.display = ""; run.style.display = "none"; set("home"); draw(); }, 200); }
  function go(d) { const n = i + d; if (n < 0 || n >= WORLDS.length) return; i = n; say("tick"); picture(i, d); draw(); if (!reduce) $("tvName").animate([{ transform: `translateX(${d * 120}px)`, opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 420, easing: "cubic-bezier(.16,1,.3,1)" }); }
  function val(d) {
    const what = mode === "panel" ? row : [0, 2, 9, 9][row]; if (what > 2) return; say("tick");
    if (what === 0) st[i].fb = fb[(fb.indexOf(st[i].fb) + d + 4) % 4]; else if (what === 1) st[i].col = clampN(st[i].col + d * 5, 0, 100); else vol = clampN(vol + d * 10, 0, 100);
    info(); sideDraw();
  }
  function act(a) {
    if (busy) return;
    if (mode === "home") { if (a === "l") go(-1); else if (a === "r") go(1); else if (a === "ok") start(); else if (a === "y") { say("menue"); set("panel"); } else if (a === "menu" || a === "back") { say("menue"); set("menu"); } }
    else if (mode === "game") { if (a === "menu" || a === "back" || a === "ok") { say("menue"); set("quick"); } }
    else if (mode === "menu") { if (a === "u" || a === "d") { row = clampN(row + (a === "d" ? 1 : -1), 0, 3); say("tick"); menuDraw(); } else if (a === "ok" && row) { say("ok"); menuDraw(T("In the app this happens after a second press.", "In der App passiert das nach einem zweiten Druck.")); } else if (a === "back" || a === "menu" || a === "ok") { say("zurueck"); set("home"); } }
    else { if (a === "u" || a === "d") { row = clampN(row + (a === "d" ? 1 : -1), 0, 3); say("tick"); sideDraw(); } else if (a === "l" || a === "r") val(a === "r" ? 1 : -1); else if (a === "ok") { if (mode === "panel" && row === 3) { set("home"); start(); } else if (mode === "quick" && row === 3) { set("game"); center(); } else if (mode === "quick" && row === 2) { say("zurueck"); set("game"); } else val(1); } else if (a === "back" || a === "menu") { say("zurueck"); set(mode === "panel" ? "home" : "game"); } }
  }
  const KEY = { ArrowLeft: "l", ArrowRight: "r", ArrowUp: "u", ArrowDown: "d", Enter: "ok", " ": "ok", Escape: "back", Backspace: "back", y: "y", Y: "y" };
  tv.addEventListener("keydown", e => { const a = KEY[e.key]; if (!a || e.ctrlKey || e.metaKey) return; e.preventDefault(); e.stopPropagation(); act(a); });
  tv.addEventListener("click", e => {
    const t = e.target.closest("[data-n],[data-r],[data-m],[data-act]"); if (!t || busy) return;
    if (t.dataset.act) act(t.dataset.act); else if (t.dataset.n) { const n = +t.dataset.n; if (mode !== "home") return; if (n === i) start(); else go(n - i); } else if (t.dataset.r) { row = +t.dataset.r; act("ok"); } else { row = +t.dataset.m; menuDraw(); act("ok"); }
  });
  $("tvSound").addEventListener("click", () => { sound = !sound; keys(); say("menue"); });
  let held = {}, rep = 0;
  function poll(now) {
    if (vis) {
      const p = [...(navigator.getGamepads ? navigator.getGamepads() : [])].find(x => x && x.connected);
      if (!!p !== pad) { pad = !!p; keys(); }
      if (p) {
        const b = n => !!(p.buttons[n] && p.buttons[n].pressed), ax = p.axes[0] || 0, ay = p.axes[1] || 0;
        const s = { l: b(14) || ax < -.6, r: b(15) || ax > .6, u: b(12) || ay < -.6, d: b(13) || ay > .6, ok: b(0), back: b(1), y: b(3), menu: b(9) };
        for (const k in s) { if (s[k] && (!held[k] || ("lrud".includes(k) && now > rep))) { rep = now + (held[k] ? 130 : 380); if (k === "back" && mode === "home") continue; act(k); } held[k] = s[k]; }
      }
      const o = { Off: 1, "2x": 2, "3x": 3, Auto: 3 }[st[i].fb]; if (mode === "game" || mode === "quick") $("tvFps").textContent = 48 * o;
    }
    requestAnimationFrame(poll);
  }
  requestAnimationFrame(poll);
  const clock = () => { $("tvClock").textContent = new Date().toLocaleTimeString(LANG === "de" ? "de-DE" : "en-GB", { hour: "2-digit", minute: "2-digit" }); }; setInterval(clock, 15000);
  picture(0); seen(tv, v => { vis = v; }); seen(tv, v => { if (v && !played) { played = true; tvFlood("Gaming Center", () => {}, 420); } }, { threshold: .45 });
  painters.push(() => { clock(); draw(); if (mode === "panel" || mode === "quick") sideDraw(); if (mode === "menu") menuDraw(); });
  const shops = $("shops"); seen(shops, v => { if (v && !shops.dataset.on) { shops.dataset.on = 1; [...shops.children].forEach((s, n) => setTimeout(() => s.classList.add("lit"), 250 + n * 130)); } }, { threshold: .5 });
})();

// ================= FrameBoost =================
(function () {
  const MODES = ["Auto", 2, 3, 4, 5, 6, 7, 8, 9, 10]; let m = 2, src = 60, t = 0, vis = false, last = 0;
  $("fbModes").innerHTML = MODES.map(x => `<button type="button" data-m="${x}"><span>${x === "Auto" ? x : x + "x"}</span></button>`).join("");
  // Auto aims at 144 and takes the nearest whole mode, like the engine
  const f = () => m === "Auto" ? clampN(Math.round(144 / src), 1, 10) : m;
  function paint() {
    const x = f(), out = src * x; $$("#fbModes button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.m === String(m))));
    $("fbWord").textContent = m === "Auto" ? "Auto" : m + "x"; $("fbWord").classList.toggle("auto", m === "Auto"); $("fbSrc").textContent = src; $("fbDst").textContent = out; $("fbInOut").textContent = src; $("fbIn").style.setProperty("--p", (src - 24) / 96 * 100 + "%");
    const a = m === "Auto" ? T(`Target 144: Auto picks ${x === 1 ? "no extra frames" : x + "x"} right now. `, `Ziel 144: Auto nimmt gerade ${x === 1 ? "keine Zusatzbilder" : x + "x"}. `) : "";
    const b = src < 40 ? T("Below 40 real FPS you are more likely to see artefacts around fast objects.", "Unter 40 echten FPS siehst du an schnellen Objekten eher Bildfehler.") : out > 160 ? T(`This needs a monitor with about ${out} Hz. Slower ones can't show every frame.`, `Dafür brauchst du einen Monitor mit etwa ${out} Hz. Langsamere zeigen nicht alle Bilder.`) : T("Calculated example, not a measurement of your PC.", "Gerechnetes Beispiel, keine Messung an deinem PC.");
    $("fbSay").textContent = a + b; frame(0);
  }
  const cs = [$("fbA"), $("fbB")]; seen($("frameboost"), v => { vis = v; });
  function frame(dt) {
    t += dt; const x = f();
    cs.forEach((c, n) => {
      const w = c.clientWidth, h = c.clientHeight, d = Math.min(2, devicePixelRatio || 1); if (c.width !== Math.round(w * d)) { c.width = Math.round(w * d); c.height = Math.round(h * d); }
      const g = c.getContext("2d"), k = n ? x : 1, gap = clampN(9000 / src, 70, 380), s = gap / k, sk = h * .2493, off = t * 150 % gap; g.setTransform(d, 0, 0, d, 0, 0); g.clearRect(0, 0, w, h);
      for (let j = -2 * k; j * s < w + gap + sk; j++) { const X = j * s + off - sk, W = Math.max(3, Math.min(s * .62, 34)); g.fillStyle = ((j % k) + k) % k ? "#e8121f" : "#fff"; g.beginPath(); g.moveTo(X + sk, 0); g.lineTo(X + sk + W, 0); g.lineTo(X + W, h); g.lineTo(X, h); g.fill(); }
    });
  }
  (function loop(now) { if (vis && !reduce) frame(Math.min(.05, (now - last) / 1000)); last = now; requestAnimationFrame(loop); })(0);
  $("fbModes").addEventListener("click", e => { const b = e.target.closest("button"); if (!b) return; m = b.dataset.m === "Auto" ? "Auto" : +b.dataset.m; paint(); if (!reduce) $("fbWord").animate([{ transform: "translateX(-90px)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 380, easing: "cubic-bezier(.16,1,.3,1)" }); });
  $("fbIn").addEventListener("input", e => { src = +e.target.value; paint(); }); addEventListener("resize", () => frame(0)); painters.push(paint);
})();

// ================= PC: what holds it back, what can be changed =================
const MODS = [
  { id: "game-mode", cat: "gaming", risk: "low", name: { en: "Windows Game Mode", de: "Windows-Spielmodus" },
    d: { en: "Lets Windows prioritize your game's CPU and GPU scheduling over background tasks while it has focus.", de: "Lässt Windows die CPU- und GPU-Planung deines Spiels vor Hintergrundaufgaben bevorzugen, solange es im Vordergrund ist." },
    w: [["HKCU\\Software\\Microsoft\\GameBar", "AutoGameModeEnabled", "1"]] },
  { id: "game-dvr", cat: "gaming", risk: "low", name: { en: "Game DVR off", de: "Game DVR aus" },
    d: { en: "Turns off the Xbox Game Bar capture buffer that quietly records gameplay and eats CPU, GPU and disk I/O.", de: "Schaltet den Aufnahmepuffer der Xbox Game Bar ab, der still mitschneidet und CPU, GPU und Festplatte belastet." },
    w: [["HKCU\\System\\GameConfigStore", "GameDVR_Enabled", "0"], ["HKCU\\Software\\Microsoft\\GameBar", "UseNexusForGameBarEnabled", "0"], ["HKCU\\Software\\Microsoft\\GameBar", "AllowAutoGameMode", "1"]] },
  { id: "power-plan", cat: "windows", risk: "low", name: { en: "High Performance plan", de: "Höchstleistung" },
    d: { en: "Switches the active power plan from Balanced to High Performance so the CPU stops downclocking while you play.", de: "Stellt den aktiven Energieplan von Ausbalanciert auf Höchstleistung, damit die CPU beim Spielen nicht heruntertaktet." },
    w: [["powercfg", "active scheme", "High Performance"]] },
  { id: "startup", cat: "windows", risk: "low", name: { en: "Startup cleanup", de: "Autostart aufräumen" },
    d: { en: "Disables non-essential startup helpers like OneDrive, Spotify or Adobe updaters. Gaming platforms and drivers are never touched.", de: "Deaktiviert unnötige Autostart-Helfer wie OneDrive, Spotify oder Adobe-Updater. Spieleplattformen und Treiber bleiben immer unberührt." },
    w: [["Startup entries", "OneDrive, Spotify, Adobe updaters …", "disabled"]] },
  { id: "bg-apps", cat: "windows", risk: "low", name: { en: "Background Store apps", de: "Store-Apps im Hintergrund" },
    d: { en: "Stops Microsoft Store apps from running and syncing in the background when you're not using them.", de: "Verhindert, dass Microsoft-Store-Apps im Hintergrund laufen und synchronisieren, wenn du sie nicht nutzt." },
    w: [["HKCU\\…\\CurrentVersion\\BackgroundAccessApplications", "GlobalUserDisabled", "1"]] },
  { id: "visual", cat: "windows", risk: "low", name: { en: "Visual effects", de: "Visuelle Effekte" },
    d: { en: "Turns off window animations, transparency and shadows so the desktop compositor uses less GPU time. Purely cosmetic.", de: "Schaltet Fensteranimationen, Transparenz und Schatten ab, damit der Desktop weniger GPU-Zeit braucht. Rein optisch." },
    w: [["HKCU\\…\\Explorer\\VisualEffects", "VisualFXSetting", "2"]] },
  { id: "power-throttling", cat: "cpu", risk: "med", admin: true, name: { en: "CPU power throttling", de: "CPU-Energiedrosselung" },
    d: { en: "Stops Windows from throttling background processes. On laptops this costs battery on the go.", de: "Verhindert, dass Windows Hintergrundprozesse drosselt. Auf Laptops kostet das Akku unterwegs." },
    w: [["HKLM\\SYSTEM\\…\\Control\\Power\\PowerThrottling", "PowerThrottlingOff", "1"]] },
  { id: "hags", cat: "gpu", risk: "med", admin: true, restart: true, name: { en: "Hardware GPU scheduling", de: "Hardware-GPU-Planung" },
    d: { en: "Lets a compatible GPU manage its own video memory queue for lower latency.", de: "Lässt eine kompatible GPU ihre Grafikspeicher-Warteschlange selbst verwalten, für weniger Latenz." },
    w: [["HKLM\\SYSTEM\\…\\Control\\GraphicsDrivers", "HwSchMode", "2"]] },
  { id: "gpu-prio", cat: "gpu", risk: "med", admin: true, name: { en: "Gaming task priority", de: "Gaming-Aufgabenpriorität" },
    d: { en: "Raises the CPU and GPU priority Windows gives the built-in \"Games\" multimedia task category.", de: "Erhöht die CPU- und GPU-Priorität, die Windows der eingebauten Multimedia-Kategorie „Games“ gibt." },
    w: [["HKLM\\…\\SystemProfile\\Tasks\\Games", "GPU Priority", "8"], ["HKLM\\…\\SystemProfile\\Tasks\\Games", "Priority", "6"], ["HKLM\\…\\SystemProfile\\Tasks\\Games", "Scheduling Category", "High"], ["HKLM\\…\\SystemProfile\\Tasks\\Games", "SFIO Priority", "High"]] },
  { id: "nvidia", cat: "gpu", risk: "med", nvidia: true, name: { en: "NVIDIA max performance", de: "NVIDIA Maximale Leistung" },
    d: { en: "Sets the global driver profile through NVIDIA's own NVAPI, the same settings as Manage 3D Settings.", de: "Setzt das globale Treiberprofil über NVIDIAs eigene NVAPI, dieselben Einstellungen wie „3D-Einstellungen verwalten“." },
    w: [["NVAPI global profile", "Power management", "Prefer max performance"], ["NVAPI global profile", "Threaded optimization", "On"], ["NVAPI global profile", "Texture filtering", "High performance"], ["NVAPI global profile", "Vertical sync", "Off"]] },
  { id: "net", cat: "network", risk: "low", admin: true, name: { en: "Network throttling", de: "Netzwerkdrosselung" },
    d: { en: "Removes the roughly 10,000 packets per second cap Windows applies while a multimedia or gaming task runs.", de: "Entfernt die Grenze von rund 10.000 Paketen pro Sekunde, die Windows setzt, solange Multimedia oder ein Spiel läuft." },
    w: [["HKLM\\…\\Multimedia\\SystemProfile", "NetworkThrottlingIndex", "0xFFFFFFFF"]] },
  { id: "ram", cat: "memory", risk: "low", admin: true, oneshot: true, name: { en: "RAM cleaner", de: "RAM-Reiniger" },
    d: { en: "Trims memory held by idle background processes and clears the standby list. Nothing is closed, no data is lost.", de: "Verkleinert den Speicher untätiger Hintergrundprozesse und leert die Standby-Liste. Nichts wird geschlossen, keine Daten gehen verloren." },
    w: [["Idle processes ≥ 20 MB", "working set", "trimmed"], ["Standby list", "cached pages", "released"]] },
  { id: "temp", cat: "storage", risk: "low", noundo: true, name: { en: "Temp file cleanup", de: "Temp-Dateien bereinigen" },
    d: { en: "Deletes leftovers from your user and system temp folders, after showing you how much space it frees.", de: "Löscht Reste aus deinen Benutzer- und System-Temp-Ordnern, nachdem es dir zeigt, wie viel Platz frei wird." },
    w: [["%TEMP%", "files", "deleted"], ["%WINDIR%\\Temp", "files", "deleted"]] }
];
(function () {
  const CASES = [
    { b: ["Graphics card", "Grafikkarte"], v: [58, 98, 61, 12], hot: 1, h: ["Graphics card holds back", "Grafik&shy;karte bremst"], s: ["It is at its limit while the processor still has room. Lower the resolution or shadows first, a new processor won't help.", "Sie ist am Limit, der Prozessor hat noch Luft. Stell zuerst Auflösung oder Schatten runter. Ein neuer Prozessor bringt hier nichts."] },
    { b: ["Processor", "Prozessor"], v: [96, 54, 66, 9], hot: 0, h: ["Processor holds back", "Prozessor bremst"], s: ["The graphics card is waiting for it. Close programs in the background and cut view distance and crowds.", "Die Grafikkarte wartet auf ihn. Schließ Programme im Hintergrund und nimm Sichtweite und Menschenmengen runter."] },
    { b: ["Memory", "Speicher"], v: [47, 63, 95, 71], hot: 2, h: ["Memory holds back", "Speicher bremst"], s: ["It is full, so Windows moves data to the drive. That is what makes games stutter. Close the browser first.", "Er ist voll, deshalb lagert Windows Daten auf das Laufwerk aus. Davon ruckeln Spiele. Schließ zuerst den Browser."] }
  ];
  const N = [["CPU", "CPU"], ["GPU", "GPU"], ["RAM", "RAM"], ["Drive", "Platte"]]; let c = 0, open, done = [], busy = false;
  const list = MODS.filter(m => m.id !== "ram" && m.id !== "temp"); open = list.slice();
  $("pillars").innerHTML = N.map(() => "<div><i></i><b></b><span></span></div>").join("");
  $("pcPick").innerHTML = CASES.map((_, n) => `<button type="button" data-c="${n}"></button>`).join("");
  function left() { const x = CASES[c]; $("pcVerdict").innerHTML = T(...x.h); $("pcSay").textContent = T(...x.s); [...$("pillars").children].forEach((p, n) => { p.classList.toggle("hot", n === x.hot); p.children[0].style.transform = `scaleY(${x.v[n] / 100})`; p.children[1].textContent = x.v[n] + " %"; p.children[2].textContent = T(...N[n]); }); $$("#pcPick button").forEach((b, n) => { b.textContent = T(...CASES[n].b); b.setAttribute("aria-pressed", String(n === c)); }); }
  function right() {
    $("openN").textContent = open.length ? open.length + T(" open", " offen") : T("All clear", "Alles frei");
    $("blocks").innerHTML = open.length ? open.slice(0, 4).map(m => { const w = m.w[0]; return `<button type="button" class="block" data-id="${m.id}"><b>${esc(L(m.name))}</b><span>${esc(L(m.d))}</span><code>${esc(w[0])} · ${esc(w[1])} → ${esc(w[2])}</code></button>`; }).join("") : `<p class="free">${T("In the app, every one of these is now in the log with its old value. One click takes it back.", "In der App steht jetzt jede davon mit altem Wert im Protokoll. Ein Klick nimmt sie zurück.")}</p>`;
    $("pcAll").textContent = T(`Change all ${open.length}`, `Alle ${open.length} ändern`); $("pcAll").hidden = !open.length; $("pcAll").style.display = open.length ? "" : "none"; $("pcBack").hidden = !done.length; $("pcBack").textContent = T(`Take back ${done.length}`, `${done.length} zurücknehmen`);
    $("log").innerHTML = (done.length ? done.slice(-4) : list.slice(0, 4)).map(m => m.w[0]).map(w => `<b>${esc(w[1])}</b>  ${T("saved", "gesichert")} <i>→ ${esc(w[2])}</i>\n${esc(w[0])}\n`).join("");
  }
  function kill(ids) { if (busy) return; busy = true; const bs = $$("#blocks .block").filter(b => ids.includes(b.dataset.id)); bs.forEach((b, n) => setTimeout(() => b.classList.add("gone"), n * 70)); setTimeout(() => { done.push(...open.filter(m => ids.includes(m.id))); open = open.filter(m => !ids.includes(m.id)); busy = false; right(); }, reduce ? 0 : 430 + bs.length * 70); }
  $("blocks").addEventListener("click", e => { const b = e.target.closest(".block"); if (b) kill([b.dataset.id]); }); $("pcAll").addEventListener("click", () => kill(open.map(m => m.id))); $("pcBack").addEventListener("click", () => { open = list.slice(); done = []; right(); });
  $("pcPick").addEventListener("click", e => { const b = e.target.closest("button"); if (b) { c = +b.dataset.c; left(); } }); painters.push(left, right);
})();

// ================= tools =================
(function () {
  const V = { shape: "cross", col: "#00FF66", len: 26, sat: 78, soft: 1, dpi: 800, sens: 1.2, fov: 104 }; let on = 0;
  const D = [["Crosshair", "Fadenkreuz", "Seven shapes, always on top. For games that don't have a good one.", "Sieben Formen, immer im Bild. Für Spiele, die kein gutes haben."], ["Colour", "Bildfarbe", "Left without, right with your values. RFB sets them on the monitor, not in the game.", "Links ohne, rechts mit deinen Werten. RFB stellt sie am Monitor ein, nicht im Spiel."], ["Smooth Motion", "Smooth Motion", "Blends moving pictures together, so fewer frames look smoother. A look, not more FPS.", "Lässt bewegte Bilder weich ineinanderlaufen. Das ist ein Look, keine zusätzlichen FPS."], ["Sens-Finder", "Sens-Finder", "How far your mouse travels for one full turn, and the same feel in other games.", "Wie weit deine Maus für eine ganze Drehung wandert, und dasselbe Gefühl in anderen Spielen."], ["Apex Config", "Apex Config", "Fewer effects and your field of view. Above 110 is unofficial, and the app tells you.", "Weniger Effekte und dein Sichtfeld. Über 110 ist inoffiziell, und das sagt dir die App."]];
  const rng = (k, en, de, a, b, s) => `<label class="slide"><span>${T(en, de)}</span><output data-o="${k}"></output><input class="bar-in" type="range" data-k="${k}" min="${a}" max="${b}" step="${s}" value="${V[k]}"></label>`, pk = (k, xs) => `<div class="pick" data-pick="${k}">${xs.map(x => `<button type="button" data-v="${x[0]}">${x[1]}</button>`).join("")}</div>`;
  const body = [
    () => `<div class="lane-art"><canvas data-w="1"></canvas></div><svg class="aim" viewBox="-60 -60 120 120" aria-hidden="true"></svg>`, () => `<div class="lane-art"><canvas data-w="2"></canvas></div><div class="after"><canvas data-w="2" style="position:absolute;inset:0;width:100%;height:100%;object-fit:cover"></canvas></div><div class="cut"></div>`,
    () => `<div class="fly step" style="top:36%"><i></i><span>${T("Without", "Ohne")}</span></div><div class="fly soft" style="top:60%"><i></i><span>${T("With", "Mit")}</span></div>`, () => `<div class="ruler"><b></b><i></i><p data-eq></p></div>`, () => `<svg class="fan" viewBox="-260 -260 520 290" aria-hidden="true"><path data-fan fill="#e8121f"/><path data-fan0 fill="none" stroke="#fff" stroke-width="3" stroke-dasharray="9 8"/></svg>`];
  const ctl = [() => pk("shape", [["cross", T("Cross", "Kreuz")], ["dot", T("Dot", "Punkt")], ["x", "X"], ["ring", T("Circle", "Kreis")]]) + `<div style="height:8px"></div>` + pk("col", [["#00FF66", T("Green", "Grün")], ["#ff3242", T("Red", "Rot")], ["#ffffff", T("White", "Weiß")]]) + rng("len", "Size", "Größe", 8, 50, 1), () => rng("sat", "Saturation", "Sättigung", 0, 100, 1), () => "", () => rng("dpi", "DPI", "DPI", 400, 3200, 50) + rng("sens", "Sens in Apex or CS2", "Sens in Apex oder CS2", .3, 5, .1), () => rng("fov", "Field of view", "Sichtfeld", 70, 130, 1)];
  const box = $("lanes");
  function build() {
    box.innerHTML = D.map((d, n) => `<div class="lane ${n === on ? "on" : ""}" data-l="${n}"><button class="lane-b" type="button" aria-expanded="${n === on}"><span>${T(d[0], d[1])}</span></button><div class="lane-in" ${n === on ? "" : "inert"}>${body[n]()}<div class="lane-txt"><h3>${T(d[0], d[1])}</h3><p>${T(d[2], d[3])}</p></div><div class="lane-ctl">${ctl[n]()}</div></div></div>`).join("");
    $$("canvas[data-w]", box).forEach(c => paintWorld(c, WORLDS[c.dataset.w], 1280, 800, .62)); upd();
  }
  function upd() {
    const q = s => box.querySelector(s), l = V.len, s = `stroke="${V.col}" stroke-width="4"`;
    q(".aim").innerHTML = V.shape === "dot" ? `<circle r="${l / 5}" fill="${V.col}"/>` : V.shape === "ring" ? `<circle r="${l}" fill="none" ${s}/><circle r="2.5" fill="${V.col}"/>` : `<g ${s} ${V.shape === "x" ? 'transform="rotate(45)"' : ""}><path d="M0 -8V${-8 - l}M0 8V${8 + l}M-8 0H${-8 - l}M8 0H${8 + l}"/></g>`;
    q(".after").style.filter = `saturate(${(V.sat / 50).toFixed(2)}) contrast(${1 + (V.sat - 50) / 260})`;
    const cm = 2.54 * 360 / (.022 * V.sens * V.dpi); q(".ruler b").textContent = num(cm, 1) + " cm"; q(".ruler i").style.width = clampN(cm / 80 * 100, 6, 100) + "%"; q("[data-eq]").textContent = `Valorant ${num(V.sens * .022 / .07, 3)}   ·   Overwatch 2 ${num(V.sens * .022 / .0066, 2)}`;
    const fan = v => { const h = v * Math.PI / 360, R = 250; return `M0 20 L${-R * Math.sin(h)} ${20 - R * Math.cos(h)} A${R} ${R} 0 0 1 ${R * Math.sin(h)} ${20 - R * Math.cos(h)} Z`; }; q("[data-fan]").setAttribute("d", fan(V.fov)); q("[data-fan0]").setAttribute("d", fan(90));
    $$("[data-k]", box).forEach(i => { const v = V[i.dataset.k]; i.style.setProperty("--p", (v - i.min) / (i.max - i.min) * 100 + "%"); box.querySelector(`[data-o="${i.dataset.k}"]`).textContent = num(v, i.dataset.k === "sens" ? 1 : 0); }); $$("[data-pick] button", box).forEach(b => b.setAttribute("aria-pressed", String(V[b.parentNode.dataset.pick] === b.dataset.v)));
  }
  box.addEventListener("input", e => { if (e.target.dataset.k) { V[e.target.dataset.k] = +e.target.value; upd(); } });
  box.addEventListener("click", e => { const p = e.target.closest("[data-v]"); if (p) { V[p.parentNode.dataset.pick] = p.dataset.v; upd(); return; } const b = e.target.closest(".lane-b"); if (!b) return; on = +b.parentNode.dataset.l; $$(".lane", box).forEach((l, n) => { l.classList.toggle("on", n === on); l.querySelector(".lane-in").inert = n !== on; l.querySelector(".lane-b").setAttribute("aria-expanded", String(n === on)); }); });
  painters.push(build);
})();

// ================= plans =================
function pickPlan(p) { $$("#names button").forEach(b => { const s = b.dataset.p === p; b.setAttribute("aria-selected", String(s)); b.tabIndex = s ? 0 : -1; }); $$("[data-plan-box]").forEach(b => { b.hidden = b.dataset.planBox !== p; }); }
$("names").addEventListener("click", e => { const b = e.target.closest("button"); if (b) pickPlan(b.dataset.p); });
$("names").addEventListener("keydown", e => { const d = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[e.key]; if (!d) return; e.preventDefault(); const bs = $$("#names button"), n = (bs.indexOf(document.activeElement) + d + 3) % 3; bs[n].focus(); pickPlan(bs[n].dataset.p); });
pickPlan("ultimate");
// ================= RELEASES (live from GitHub, static fallback in the markup) =================
let releases = null;
const RELNOTES = {
  "v1.6.0": { en: "Ultimate: FrameBoost Auto, up to 10x, per game", de: "Ultimate: FrameBoost Auto, bis 10x, pro Spiel" },
  "v1.5.3": { en: "FrameBoost 3x, flick guard, Picture page", de: "FrameBoost 3x, Flick-Schutz, Bildfarbe" },
  "v1.3.4": { en: "Buy Premium in the app", de: "Premium direkt in der App kaufen" },
  "v1.3.3": { en: "Full German and Russian translation, Discord link", de: "Komplett auf Deutsch und Russisch, Discord-Link" },
  "v1.3.2": { en: "The app knows its own version", de: "Die App kennt ihre eigene Version" },
  "v1.3.1": { en: "FrameBoost window picker and update pop-up", de: "FrameBoost-Fensterauswahl und Update-Hinweis" },
  "v1.3.0": { en: "Stable release with the racing redesign", de: "Stabile Version mit dem Racing-Redesign" }
};
function fmtDate(iso) {
  try { return new Date(iso).toLocaleDateString(LANG === "de" ? "de-DE" : "en-GB", { day: "numeric", month: "short", year: "numeric" }); } catch { return iso.slice(0, 10); }
}
function renderReleases() {
  if (!releases || !releases.length) return;
  const r = releases[0];
  const tag = r.tag_name.startsWith("v") ? r.tag_name : "v" + r.tag_name;
  $("dlVer").textContent = tag;
  $("heroVer").textContent = tag;
  const exe = (r.assets || []).find(a => /\.exe$/i.test(a.name));
  $("dlMeta").textContent = (LANG === "de" ? "Veröffentlicht " : "Released ") + fmtDate(r.published_at)
    + (exe ? " · " + (exe.size / 1048576).toFixed(0) + " MB" : "") + " · ";
  if (exe) $("dlBtn").href = exe.browser_download_url;
  $("rel").innerHTML = releases.slice(0, 4).map(x => {
    const t = x.tag_name.startsWith("v") ? x.tag_name : "v" + x.tag_name;
    const bold = ((x.body || "").match(/\*\*(.+?)\*\*/) || [])[1];
    const name = RELNOTES[t] ? L(RELNOTES[t]) : (x.name || "").replace(/^v?[\d.]+(-\w+)?\s*[:·-]?\s*/, "") || (bold ? bold.replace(/:$/, "") : (LANG === "de" ? "Versionshinweise" : "Release notes"));
    return `<li><b>${esc(t)}</b><a href="${esc(x.html_url)}">${esc(name)}</a><time datetime="${esc(x.published_at)}">${esc(fmtDate(x.published_at))}</time></li>`;
  }).join("");
}
function loadReleases() {
  return fetch("https://api.github.com/repos/RESET-Y/reset-fps-booster/releases?per_page=100", { headers: { Accept: "application/vnd.github+json" } })
    .then(r => r.ok ? r.json() : null)
    .then(list => {
      if (!Array.isArray(list)) return;
      // Early versions are not offered here: they are for early-access accounts (konto.html).
      releases = list.filter(x => !x.draft); // people here may load early versions
      renderReleases();
      // every installer download of every release; the auto-updater fetches the same file, so updates count too
      live.downloads = releases.reduce((n, x) => n + (x.assets || []).filter(a => /\.exe$/i.test(a.name)).reduce((m, a) => m + a.download_count, 0), 0);
      renderLive();
    })
    .catch(() => {});
}

// ---------- live counter: real numbers only. Downloads from GitHub, accounts and Premium from the database ----------
const live = { downloads: null, accounts: null, premium: null, at: 0 };
const fmtNum = n => num(n);
function renderLive() {
  const strip = $("liveStrip");
  let any = false;
  strip.querySelectorAll(".live-cell").forEach(cell => {
    const v = live[cell.dataset.k];
    cell.hidden = v == null;
    if (v == null) return;
    any = true;
    const num = cell.querySelector(".num"), from = +(cell.dataset.v || 0);
    cell.dataset.v = v;
    if (from === v || reduce || document.hidden || !strip.dataset.shown) { num.textContent = fmtNum(v); return; }
    if (v > from) { cell.classList.add("bump"); setTimeout(() => cell.classList.remove("bump"), 1400); }
    const t0 = performance.now();
    (function f(now) { const k = Math.min(1, (now - t0) / 900); num.textContent = fmtNum(Math.round(from + (v - from) * (1 - Math.pow(1 - k, 3)))); if (k < 1) requestAnimationFrame(f); })(t0);
  });
  strip.hidden = !any;
  if (any) strip.dataset.shown = "1";
  renderAgo();
}
function renderAgo() {
  const el = $("liveAgo");
  if (!live.at) { el.textContent = ""; return; }
  const s = Math.max(0, Math.round((Date.now() - live.at) / 1000));
  el.textContent = LANG === "de" ? (s < 5 ? "GERADE AKTUALISIERT" : `AKTUALISIERT VOR ${s} S`) : (s < 5 ? "UPDATED JUST NOW" : `UPDATED ${s}S AGO`);
}
function loadStats(first) {
  if (document.hidden && !first) return;
  RFB.publicRpc("public_stats")
    .then(x => { if (!x) return; live.accounts = x.accounts; live.premium = x.premium; live.at = Date.now(); renderLive(); })
    .catch(() => {});
}
loadReleases(); loadStats(true);
setInterval(loadStats, 30000);
setInterval(() => { if (!document.hidden) loadReleases(); }, 600000);
setInterval(renderAgo, 5000);
document.addEventListener("visibilitychange", () => { if (!document.hidden && Date.now() - live.at > 30000) loadStats(); });

// ---------- account: signed in, a purchase goes straight to the account ----------
function renderAcct() {
  const u = window.RFB && RFB.user;
  document.querySelectorAll("[data-plan]").forEach(a => { a.href = RFB.checkoutUrl(a.dataset.plan); });
  // Christmas deal: shown only until its end, so nothing has to be removed by hand.
  document.querySelectorAll("[data-deal-until]").forEach(el => { el.hidden = Date.now() > Date.parse(el.dataset.dealUntil); });
  const bar = $("acctBar");
  const offer = window.__offer
    ? (LANG === "de" ? `<span class="offer">Code <b>${esc(__offer.code)}</b> aktiv: ${__offer.discount_percent} % Rabatt${__offer.discount_forever ? "" : " (beim Abo auf den ersten Monat)"}. Wird beim Bezahlen automatisch eingetragen.</span>`
                     : `<span class="offer">Code <b>${esc(__offer.code)}</b> applied: ${__offer.discount_percent}% off${__offer.discount_forever ? "" : " (first month on the monthly plan)"}. It's filled in at checkout automatically.</span>`)
    : "";
  bar.innerHTML = offer + (u
    ? (LANG === "de" ? `Angemeldet als <b>${esc(u.email)}</b>. Der Kauf geht direkt auf deinen Account. <a href="konto.html">Konto</a>`
                     : `Signed in as <b>${esc(u.email)}</b>. Your purchase goes straight to your account. <a href="konto.html">Account</a>`)
    : (LANG === "de" ? `Zum Kaufen brauchst du einen RESET-Account. <a href="konto.html">Anmelden oder Account erstellen</a>, Premium landet dann automatisch darauf.`
                     : `Buying needs a RESET account. <a href="konto.html">Sign in or create one</a>, and Premium lands on it by itself.`));
}
// A streamer's code: show what it gives, or forget it if it no longer exists.
if (RFB.referral) RFB.publicRpc("affiliate_offer", { p_code: RFB.referral })
  .then(o => { if (o) window.__offer = o; else RFB.dropReferral(); renderAcct(); })
  .catch(() => {});

painters.push(renderAcct, renderReleases, () => { if ($("liveStrip").dataset.shown) renderLive(); });

setLang(store.get("rfb-lang") || ((navigator.language || "").toLowerCase().startsWith("de") ? "de" : "en"));
