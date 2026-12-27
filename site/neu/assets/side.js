/* A page beside the robot that is not the start page (konto.html). <html data-pose="..."> says how he stands; fire "pose" after changing it. */
(() => {
  const sec = document.querySelector("main > section"), pic = document.getElementById("botStill"), root = document.documentElement;
  const room = () => { const H = innerHeight; return innerWidth >= 900 ? { x: 0, y: 50, w: sec.offsetLeft, h: H - 90 } : { x: 0, y: 56, w: innerWidth, h: Math.max(120, sec.offsetTop - 56) }; };
  const place = () => { const r = room(); pic.style.cssText = `left:${r.x + r.w / 2}px;top:${r.y}px;height:${r.h}px;--bh:${r.h}px`; if (window.RFBBot) RFBBot.place(r); };
  const go = () => { if (window.RFBBot) RFBBot.go(root.dataset.pose, room()); };
  addEventListener("resize", place); addEventListener("pose", go); addEventListener("botready", go); place();
})();
