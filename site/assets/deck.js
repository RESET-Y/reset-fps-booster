/* The page is one stage: the robot stands in the middle, every topic opens beside him.
   Addresses stay the old ones (#frameboost, #premium ...), so links from outside and the back button work.
   Without this script the page is an ordinary long page. */
"use strict";
(() => {
  const root = document.documentElement, pages = $$("main > section[id]"), order = pages.map(p => p.id);
  const wide = () => innerWidth >= 900;
  let now = "top";

  // ---- sub-tabs, built from the markup
  $$("[data-tabs]").forEach((box, n) => {
    const tabs = [...box.children].filter(c => c.matches("[data-tab]")), bar = document.createElement("div");
    bar.className = "subs"; bar.setAttribute("role", "tablist");
    const pick = (i, focus) => tabs.forEach((t, k) => { const on = k === i, b = bar.children[k]; t.classList.toggle("on", on); b.setAttribute("aria-selected", String(on)); b.tabIndex = on ? 0 : -1; if (on && focus) b.focus(); if (on) t.closest("section").scrollTop = 0; });
    tabs.forEach((t, i) => { const b = document.createElement("button"); b.type = "button"; b.setAttribute("role", "tab"); b.id = `sub-${n}-${i}`; t.id = t.id || `subp-${n}-${i}`; b.setAttribute("aria-controls", t.id); t.setAttribute("role", "tabpanel"); t.setAttribute("aria-labelledby", b.id); b.addEventListener("click", () => { pick(i); dispatchEvent(new Event("resize")); }); bar.appendChild(b); });
    bar.addEventListener("keydown", e => { const d = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (!d) return; e.preventDefault(); e.stopPropagation(); pick(([...bar.children].indexOf(document.activeElement) + d + tabs.length) % tabs.length, true); });
    box.prepend(bar); pick(0);
    painters.push(() => tabs.forEach((t, i) => { bar.children[i].textContent = T(t.dataset.en, t.dataset.dt); }));
  });

  // ---- close and next, at the foot of every page
  pages.forEach((p, i) => {
    const x = document.createElement("a"); x.className = "shut"; x.href = "#top"; x.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><path d="M5 5l14 14M19 5L5 19" stroke="currentColor" stroke-width="3"/></svg>'; p.prepend(x);
    p.tabIndex = -1;
    painters.push(() => x.setAttribute("aria-label", T("Close, back to the start", "Schließen, zurück zum Start")));
  });

  // ---- where the robot may stand
  function room() {
    const W = innerWidth, H = innerHeight, bar = 70;
    if (now === "top") {
      if (!wide()) { const t = $("home").querySelector(".home-l").getBoundingClientRect(); return { x: 0, y: bar - 6, w: W, h: Math.max(200, t.top - bar + 26) }; }
      const l = $("home").querySelector(".home-l").getBoundingClientRect().right, r = $("home").querySelector(".spots").getBoundingClientRect().left; return { x: l - 40, y: bar - 14, w: Math.max(320, r - l + 20), h: H - bar - 10 };
    }
    const s = $(now), p = { left: s.offsetLeft, top: s.offsetTop }; return wide() ? { x: 0, y: bar - 20, w: p.left, h: H - bar - 20 } : { x: 0, y: bar - 14, w: W, h: Math.max(120, p.top - bar + 14) };
  }
  const tell = fresh => { const b = window.RFBBot; if (b) fresh ? b.go(now, room()) : b.place(room()); };

  // ---- going somewhere
  function show(id, quiet) {
    const el = id && id !== "top" ? $(id) : null, sec = el && el.closest("main > section"), to = sec ? sec.id : "top";
    const old = now; now = to; root.dataset.page = to;
    pages.forEach(p => { const on = p.id === to; p.classList.toggle("open", on); p.inert = !on; });
    $("home").inert = to !== "top";
    $$("#hdr nav a").forEach(a => { const on = a.getAttribute("href") === "#" + to; a.classList.toggle("here", on); on ? a.setAttribute("aria-current", "page") : a.removeAttribute("aria-current"); });
    if (sec) {
      sec.scrollTop = 0; if (el !== sec) { const tab = el.closest("[data-tab]"); if (tab && !tab.classList.contains("on")) $(tab.getAttribute("aria-labelledby")).click(); el.scrollIntoView({ block: "start" }); }
      if (!quiet) sec.focus({ preventScroll: true });
      if (!reduce && old !== to && sec.animate) { const s = innerHeight * .25, w = sec.offsetWidth, y = wide(); sec.animate(y ? [{ clipPath: `polygon(${w + s}px 0, ${w + s}px 0, ${w}px 100%, ${w}px 100%)` }, { clipPath: `polygon(${-0}px 0, ${w + s}px 0, ${w}px 100%, ${-s}px 100%)` }] : [{ transform: "translateY(60%)" }, { transform: "none" }], { duration: old === "top" ? 520 : 380, easing: "cubic-bezier(.16,1,.3,1)" }); }
    }
    tell(true); if (to === "premium") planPose(); if (to === "frameboost") boost();
    dispatchEvent(new Event("resize"));
  }
  document.addEventListener("click", e => {
    const a = e.target.closest && e.target.closest('a[href^="#"]');
    if (!a || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey) return;
    const id = a.getAttribute("href").slice(1); if (id !== "top" && !$(id)) return;
    e.preventDefault(); e.stopImmediatePropagation();
    hdr.classList.remove("open"); burger.setAttribute("aria-expanded", "false");
    if (location.hash.slice(1) !== id) history.pushState(null, "", id === "top" ? location.pathname + location.search : "#" + id);
    show(id);
  }, true);
  addEventListener("popstate", () => show(location.hash.slice(1), true)); addEventListener("hashchange", () => { if (location.hash.slice(1) !== now) show(location.hash.slice(1), true); });
  addEventListener("keydown", e => {
    if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName) || e.target.closest("[role=tablist],[role=application]")) return;
    if (e.key === "Escape" && now !== "top") { $$(`a[href="#top"]`)[0].click(); return; }
    const d = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (!d) return;
    const all = ["top", "center", "frameboost", "pc", "tools", "undo", "premium", "faq"], i = all.indexOf(now), n = all[(Math.max(0, i) + d + all.length) % all.length]; e.preventDefault();
    history.pushState(null, "", n === "top" ? location.pathname + location.search : "#" + n); show(n, true);
  });

  // ---- the robot answers what you do on the page
  const bot = f => { if (window.RFBBot) f(window.RFBBot); };
  const planPose = () => { const b = document.querySelector("#names [aria-selected=true]"); if (b) bot(r => r.plan(b.dataset.p)); };
  const boost = () => { const b = document.querySelector("#fbModes [aria-pressed=true]"), m = b ? b.dataset.m : "2"; bot(r => { r.energy(now === "frameboost" ? .7 + (m === "Auto" ? 5 : +m) * .13 : 1); }); };
  $("names").addEventListener("click", () => requestAnimationFrame(planPose)); $("names").addEventListener("keydown", () => requestAnimationFrame(planPose));
  $("fbModes").addEventListener("click", () => requestAnimationFrame(() => { boost(); bot(r => r.pulse()); }));
  for (const id of ["blocks", "pcAll", "dlBtn", "pcPick"]) $(id).addEventListener("click", () => bot(r => r.pulse()));
  $$(".spot").forEach(s => { const on = () => bot(r => r.hot(s.dataset.part)), off = () => bot(r => r.hot(null)); s.addEventListener("pointerenter", on); s.addEventListener("focus", on); s.addEventListener("pointerleave", off); s.addEventListener("blur", off); });

  // robot or car
  const morph = $("morph"), shape = () => { morph.hidden = !root.classList.contains("has-car"); const c = root.classList.contains("as-car"); morph.textContent = c ? T("Robot", "Zum Roboter") : T("Transform", "Verwandeln"); };
  morph.addEventListener("click", () => bot(r => r.change())); addEventListener("botshape", shape); painters.push(shape);

  let raf = 0; addEventListener("resize", () => { cancelAnimationFrame(raf); raf = requestAnimationFrame(() => { const r = room(), i = $("botStill"); i.style.cssText = `left:${r.x + r.w / 2}px;top:${r.y}px;height:${r.h}px;--bh:${r.h}px`; tell(false); }); });
  addEventListener("botready", () => { tell(true); if (now === "premium") planPose(); boost(); });
  painters.push(() => requestAnimationFrame(() => dispatchEvent(new Event("resize"))));
  root.classList.add("deck"); painters.forEach(f => f());
  show(location.hash.slice(1), true); document.fonts.ready.then(() => dispatchEvent(new Event("resize")));
})();
