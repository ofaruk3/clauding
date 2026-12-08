"use strict";
// Same idea as ../saat.js: every looping CSS animation is paused and stepped by hand, so an open panel does not
// make Chromium recomposite on every refresh of a 240 Hz display. The slow nebula drifts at 5 fps, the rest at 30.
(() => {
  const FPS = 30, YAVAS_FPS = 5, YAVAS = new Set(["suz1", "suz2"]);
  let sonYavas = -Infinity;
  function tik() {
    if (!document.body.classList.contains("acik")) return;
    const simdi = document.timeline.currentTime;
    if (simdi == null) return;
    const yavasSirasi = simdi - sonYavas >= 1000 / YAVAS_FPS;
    if (yavasSirasi) sonYavas = simdi;
    for (const a of document.getAnimations()) {
      if (!(a instanceof CSSAnimation) || a.effect.getComputedTiming().iterations !== Infinity) continue;
      if (a.__t0 === undefined) { a.__t0 = simdi - (a.currentTime || 0); a.pause(); }
      if (YAVAS.has(a.animationName) && !yavasSirasi) continue;
      a.currentTime = simdi - a.__t0;
    }
  }
  setInterval(tik, 1000 / FPS);
})();
