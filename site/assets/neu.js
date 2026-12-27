// The 2.0 website for people who may use early versions (early code or Ultimate), until 2.0 is out for everyone.
// It lives in /neu/ on the same address, so the sign-in is shared. This file runs on the old and on the new pages:
// old page + early access -> the same page in /neu/;  new page without early access -> back to the old one.
// ?alt=1 keeps the old pages for this tab. Remove this file, its script tags and /neu/ when 2.0 goes live.
(function () {
  const KEY = "rfb-neu", neu = /^\/neu(\/|$)/.test(location.pathname), q = new URLSearchParams(location.search);
  const get = (s, k) => { try { return s.getItem(k); } catch { return null; } }, put = (s, k, v) => { try { v === null ? s.removeItem(k) : s.setItem(k, v); } catch {} };
  const session = () => { const s = get(localStorage, "rfb-session"); return !!s && s !== "null"; };
  if (q.get("alt") === "1") put(sessionStorage, "rfb-alt", "1"); else if (q.get("alt") === "0") put(sessionStorage, "rfb-alt", null);
  // a sign-in that just comes back (#access_token), and a purchase on its way to the checkout, are finished where they are
  const busy = () => /access_token=|error=|error_code=/.test(location.hash) || q.has("buy") || !!(window.RFB && RFB.pending);
  const go = to => { if (!busy()) location.replace(to + location.search + location.hash); };
  const there = () => go("/neu" + location.pathname), back = () => { put(localStorage, KEY, null); go(location.pathname.replace(/^\/neu/, "") || "/"); };
  const old = get(sessionStorage, "rfb-alt") === "1";
  if (neu ? !session() : false) return back();
  if (!neu && old) return;
  if (!neu && session() && get(localStorage, KEY) === "1") return there();
  // ask the account; right away when signed in, otherwise as soon as somebody signs in here
  const ask = async () => {
    let e; try { e = await RFB.rpc("early_access_status"); } catch { return; }          // no answer: change nothing
    if (e && e.active) { put(localStorage, KEY, "1"); if (!neu) there(); } else if (e) { if (neu) back(); else put(localStorage, KEY, null); }
  };
  document.addEventListener("DOMContentLoaded", () => {
    if (!window.RFB) return; if (session()) return ask();
    const t = setInterval(() => { if (session()) { clearInterval(t); ask(); } }, 700);
  });
})();
