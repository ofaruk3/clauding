"use strict";
// Capped clock for looping CSS animations.
// Chromium draws a new frame on every display refresh while any animation runs, and each frame
// recomposites the whole full-screen page. On a 240 Hz monitor the scene alone kept the GPU ~20 % busy
// (measured 2026-11-18, two working tiles). The keyframes stay in CSS; here every infinite CSS animation
// is paused and stepped by hand: the slow drifting light at 5 fps (a 90 s drift, steps are invisible),
// everything else at 60 fps. Same picture, ~3 % GPU. One-shot animations and transitions (arrivals,
// hovers, layout slides) are left alone and run at full refresh rate.
(() => {
  const FPS = 60, YAVAS_FPS = 5, YAVAS = new Set(["suzul"]);
  let sonYavas = -Infinity;
  function tik() {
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
  tik();
})();
