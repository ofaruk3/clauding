"use strict";
// Clauding notification panel: what Claude wants to show you (images, videos, links, files) as cards you click,
// each Claude's running jobs as small progress rings, and the day's finished jobs as a constellation.
// Clauding (BildirimPaneli.cs) owns the state and sends it here; the page only draws and reports what you did.
const host = window.chrome && window.chrome.webview;
const gonder = (m) => host && host.postMessage(m);
const kac = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

const METIN = {
  tr: {
    isSuruyor: 'iş sürüyor', isYok: 'şu an iş yok', yildizN: (n) => `bugün ${n} yıldız`, yildizYok: 'bugün henüz yıldız yok',
    bosGok: 'Biten her iş buraya yıldız olur', gosterdiklerim: 'Sana gösterdiklerim', sonra: 'Sonra bakacakların',
    ipucu: '<b>Tıkla</b> aç · <b>kaydır</b> kaldır · <b>tekerleğe bas</b> sonraya bırak', bosNot: 'Claude sana bir şey gösterince burada belirir.',
    kapat: 'Kapat', klasorde: 'Klasörde göster', uygulamada: 'Uygulamada aç', tarayicida: 'Tarayıcıda aç', dosyaAc: 'Aç',
    simdi: 'şimdi', dkOnce: (n) => `${n} dk önce`, saOnce: (n) => `${n} sa önce`, dun: 'dün',
    ay: ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'],
    buyut: '▶ büyüt', gorsel: (n) => `${n} görsel`, bitti: 'Bitti', yok: 'Dosya bulunamadı', yeniKart: (n) => `${n} yeni kart`, suruyor: 'sürüyor',
    sn: 'sn', dk: 'dk', sa: 'sa',
  },
  en: {
    isSuruyor: 'running', isYok: 'nothing running', yildizN: (n) => `${n} star${n === 1 ? '' : 's'} today`, yildizYok: 'no stars yet today',
    bosGok: 'Every finished job becomes a star here', gosterdiklerim: 'Shown to you', sonra: 'Look later',
    ipucu: '<b>Click</b> open · <b>swipe</b> dismiss · <b>middle-click</b> later', bosNot: 'When Claude shows you something, it lands here.',
    kapat: 'Close', klasorde: 'Show in folder', uygulamada: 'Open in app', tarayicida: 'Open in browser', dosyaAc: 'Open',
    simdi: 'now', dkOnce: (n) => `${n} min ago`, saOnce: (n) => `${n} h ago`, dun: 'yesterday',
    ay: ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'],
    buyut: '▶ expand', gorsel: (n) => `${n} images`, bitti: 'Done', yok: 'File not found', yeniKart: (n) => `${n} new card${n === 1 ? '' : 's'}`, suruyor: 'running',
    sn: 's', dk: 'min', sa: 'h',
  },
};
let DIL = 'tr';
const T = (k, ...a) => { const v = (METIN[DIL] || METIN.tr)[k]; return typeof v === 'function' ? v(...a) : v; };
const $ = (s, r = document) => r.querySelector(s);
const YILDIZ = 'M12 0 C13 8 16 11 24 12 C16 13 13 16 12 24 C11 16 8 13 0 12 C8 11 11 8 12 0Z';
const R = 46, C = 2 * Math.PI * R;
const panel = $('.panel'), gokyuzu = $('.gokyuzu'), hat = $('.hat');

function yay(i, n) {
  const bosluk = 0.16, a0 = (i / n) * 2 * Math.PI + bosluk / 2, a1 = ((i + 1) / n) * 2 * Math.PI - bosluk / 2;
  const p = a => [50 + R * Math.cos(a), 50 + R * Math.sin(a)];
  const [x0, y0] = p(a0), [x1, y1] = p(a1);
  return `M${x0} ${y0} A${R} ${R} 0 0 1 ${x1} ${y1}`;
}

// ---- takımyıldız: dallanan, gerçek yıldız haritası gibi bir şekil ----
// [x, y] (0..1), ebeveyn indeksi
const SEKIL = [[.13, .60, -1], [.25, .38, 0], [.39, .50, 1], [.50, .27, 2], [.63, .40, 3], [.73, .20, 4], [.86, .33, 5], [.77, .62, 4], [.92, .58, 6], [.33, .78, 2], [.56, .70, 7], [.05, .30, 1]];
let yildizlar = []; // {g, el, x, y, r, p, d, bekliyor}
const NS = 'http://www.w3.org/2000/svg', DONGU = 9;
const RENK = ['255 228 204', '255 214 172', '232 236 255', '255 238 220', '255 222 190'];
function olcu() { return [gokyuzu.clientWidth, gokyuzu.clientHeight]; }
function konum(i) { const [W, H] = olcu(); const [x, y] = SEKIL[i % SEKIL.length]; return [x * W, y * H]; }
function ebeveyn(i) { return i < SEKIL.length ? SEKIL[i][2] : -1; }
function derinlik(i) { let d = 0, p = ebeveyn(i); while (p >= 0) { d++; p = ebeveyn(p); } return d; }
const yanik = i => i < yildizlar.length && !yildizlar[i].bekliyor;
function svgEl(ad, ozl) { const e = document.createElementNS(NS, ad); for (const k in ozl) e.setAttribute(k, ozl[k]); return e; }
// çizgi yıldız merkezinden çıkar, kenarında durur
function uclar(i) {
  const y = yildizlar[i], a = yildizlar[y.p];
  const dx = y.x - a.x, dy = y.y - a.y, L = Math.hypot(dx, dy) || 1, ux = dx / L, uy = dy / L, g1 = a.r + 5, g2 = y.r + 5;
  return [a.x + ux * g1, a.y + uy * g1, y.x - ux * g2, y.y - uy * g2];
}
function hatCizgi(i) {
  const [x1, y1, x2, y2] = uclar(i);
  const l = svgEl('line', { x1, y1, x2, y2, 'data-i': i, 'data-p': yildizlar[i].p, class: 'yol' });
  // nefes ortak saate bağlı: yeni çizgi eklenince ötekiler baştan başlamaz, dalga kökten dallara akar
  l.style.animationDelay = (derinlik(i) * 0.8 - (performance.now() / 1000) % DONGU).toFixed(2) + 's';
  return l;
}
function siraGuncelle() {
  const n = yildizlar.findIndex(y => y.bekliyor), sira = n >= 0 ? n : yildizlar.length;
  hat.querySelectorAll('circle.golge').forEach(c => { const s = +c.dataset.g === sira; c.classList.toggle('sira', s); c.setAttribute('r', s ? 1.8 : 1.3); });
}
function cizgileriCiz() {
  const [W, H] = olcu();
  hat.setAttribute('viewBox', `0 0 ${W} ${H}`);
  hat.innerHTML = '';
  // günün iskeleti: henüz yanmamış yıldızlar ve bağları soluk
  SEKIL.forEach(([x, y, p], i) => { if (!yanik(i) && p >= 0) hat.appendChild(svgEl('line', { class: 'golge', 'data-g': i, x1: SEKIL[p][0] * W, y1: SEKIL[p][1] * H, x2: x * W, y2: y * H })); });
  SEKIL.forEach(([x, y], i) => { if (!yanik(i)) hat.appendChild(svgEl('circle', { class: 'golge', 'data-g': i, cx: x * W, cy: y * H, r: 1.3 })); });
  yildizlar.forEach((y, i) => { if (y.p >= 0 && !y.bekliyor) hat.appendChild(hatCizgi(i)); });
  siraGuncelle();
}
function yildizEl(g, i) {
  const [x, y] = konum(i);
  const r = Math.min(4, 2.3 + Math.sqrt(g.sure || 10) * 0.25); // uzun iş = parlak yıldız
  const el = document.createElement('div');
  el.className = 'yld';
  el.style.left = x + 'px'; el.style.top = y + 'px';
  const t = 5.5 + ((i * 2.3) % 3.5), t2 = 7 + ((i * 1.9) % 4);
  el.style.cssText += `--r:${r}px;--renk:${RENK[i % RENK.length]};--t:${t}s;--g:${-((i * 3.1) % t)}s;--t2:${t2}s;--g2:${-((i * 1.3) % t2)}s`;
  const saat = g.saat || new Date().toTimeString().slice(0, 5);
  el.innerHTML = `<i class="hale"></i><i class="ic"></i><i class="sivri"></i><i class="sivri2"></i><i class="dalga"></i><i class="cek"></i><span class="vur"></span><span class="ad">${kac(g.baslik)}<br><em>${kac(g.oturum || '')} · ${saat}</em></span>`;
  el.addEventListener('mouseenter', () => hat.querySelectorAll(`line[data-i="${i}"], line[data-p="${i}"]`).forEach(l => l.classList.add('vurgu')));
  el.addEventListener('mouseleave', () => hat.querySelectorAll('line.vurgu').forEach(l => l.classList.remove('vurgu')));
  gokyuzu.appendChild(el);
  return { g, el, x, y, r, p: ebeveyn(i), d: derinlik(i) };
}
function yildizMetni() {
  const n = yildizlar.filter(y => !y.bekliyor).length;
  $('.biten').textContent = n ? T('yildizN', n) : T('yildizYok');
  $('.gokyuzu .bos').style.opacity = yildizlar.length ? 0 : 1;
}
function yerlestir() { yildizlar.forEach((y, i) => { [y.x, y.y] = konum(i); y.el.style.left = y.x + 'px'; y.el.style.top = y.y + 'px'; }); cizgileriCiz(); }
window.addEventListener('resize', yerlestir);

// yeni bağ ebeveynden yeni yıldıza doğru çizilir; ucunda bir ışık taşır
function bagCiz(i, sure) {
  if (!yildizlar[i] || yildizlar[i].p < 0) return;
  const l = hatCizgi(i); hat.appendChild(l);
  const L = l.getTotalLength(), egri = 'cubic-bezier(.45,.05,.35,1)';
  l.style.strokeDasharray = L;
  l.animate([{ strokeDashoffset: L }, { strokeDashoffset: 0 }], { duration: sure, easing: egri, fill: 'backwards' })
    .finished.then(() => (l.style.strokeDasharray = ''));
  const [x1, y1, x2, y2] = uclar(i);
  isikGezdir([[x1, y1], [x2, y2]], sure, egri);
}
function isikGezdir(noktalar, sure, egri = 'linear') {
  const p = document.createElement('i'); p.className = 'parilti'; gokyuzu.appendChild(p);
  let top = 0; const uz = [0]; for (let k = 1; k < noktalar.length; k++) { top += Math.hypot(noktalar[k][0] - noktalar[k - 1][0], noktalar[k][1] - noktalar[k - 1][1]); uz.push(top); }
  const kare = noktalar.map(([x, y], k) => ({ transform: `translate(${x}px,${y}px)`, offset: top ? uz[k] / top : k }));
  p.animate(kare, { duration: sure, easing: egri, fill: 'forwards' }).finished.then(() => p.remove());
  p.animate([{ opacity: 0 }, { opacity: 1, offset: .12 }, { opacity: 1, offset: .82 }, { opacity: 0 }], { duration: sure, easing: 'linear', fill: 'forwards' });
  return uz.map(u => (top ? u / top : 0) * sure);
}
// varış: önce sakin bir çekirdek, sonra açılan ışınlar ve yumuşak hale
function tutus(y) {
  const q = s => y.el.querySelector(s);
  y.el.classList.remove('bekliyor');
  const yumusak = 'cubic-bezier(.16,1,.3,1)';
  q('.cek').animate([{ scale: .45, opacity: 1 }, { scale: 1.45, offset: .3 }, { scale: 1 }], { duration: 1100, easing: yumusak });
  q('.ic').animate([{ opacity: 0, scale: .4 }, { opacity: 1, scale: 1.6, offset: .3 }, { opacity: .8, scale: 1 }], { duration: 1400, delay: 60, easing: yumusak, fill: 'backwards' });
  q('.sivri').animate([{ opacity: 0, scale: 0, rotate: '-35deg' }, { opacity: 1, scale: 1.7, rotate: '0deg', offset: .35 }, { opacity: .8, scale: 1, rotate: '0deg' }], { duration: 1700, delay: 120, easing: yumusak, fill: 'backwards' });
  q('.sivri2').animate([{ opacity: 0, scale: 0 }, { opacity: .8, scale: 1.4, offset: .4 }, { opacity: .5, scale: 1 }], { duration: 1600, delay: 260, easing: yumusak, fill: 'backwards' });
  q('.hale').animate([{ opacity: 0, scale: .3 }, { opacity: 1, scale: 1.25, offset: .4 }, { opacity: .72, scale: .95 }], { duration: 2200, delay: 80, easing: yumusak, fill: 'backwards' });
  q('.dalga').animate([{ opacity: .8, scale: .4 }, { opacity: 0, scale: 6 }], { duration: 1500, delay: 100, easing: 'cubic-bezier(.2,.7,.3,1)', fill: 'backwards' });
}
// iskeletin o yıldıza ait soluk izi söner
function golgeSil(i) {
  hat.querySelectorAll(`[data-g="${i}"]`).forEach(e => { e.style.transition = 'opacity .6s'; e.style.opacity = 0; setTimeout(() => e.remove(), 650); });
}
// ara sıra bir ışık, yanmış bir yıldızdan dallar boyunca uca kadar akar; geçtiği yıldızlar hafifçe parlar
function isiltiGonder() {
  if (!document.body.classList.contains('acik') || document.hidden) return;
  const yanan = yildizlar.map((y, i) => i).filter(yanik);
  const cocuk = i => yanan.filter(k => yildizlar[k].p === i);
  const baslar = yanan.filter(i => cocuk(i).length);
  if (!baslar.length) return;
  let i = baslar[Math.floor(Math.random() * baslar.length)]; const yol = [i];
  while (yol.length < 5) { const c = cocuk(i); if (!c.length) break; i = c[Math.floor(Math.random() * c.length)]; yol.push(i); }
  let L = 0; for (let k = 1; k < yol.length; k++) L += Math.hypot(yildizlar[yol[k]].x - yildizlar[yol[k - 1]].x, yildizlar[yol[k]].y - yildizlar[yol[k - 1]].y);
  const sure = Math.max(1400, L / 55 * 1000);
  const anlar = isikGezdir(yol.map(k => [yildizlar[k].x, yildizlar[k].y]), sure, 'cubic-bezier(.4,0,.6,1)');
  yol.forEach((k, n) => { if (n === 0) return; setTimeout(() => { const ic = yildizlar[k] && yildizlar[k].el.querySelector('.ic'); ic && ic.animate([{ scale: 1 }, { scale: 1.45, opacity: 1, offset: .3 }, { scale: 1 }], { duration: 900, easing: 'cubic-bezier(.16,1,.3,1)' }); }, anlar[n] - 120); });
}
(function isiltiDongusu() { setTimeout(() => { isiltiGonder(); isiltiDongusu(); }, 4500 + Math.random() * 3500); })();
cizgileriCiz();

// tek, kesintisiz bir yay: yavaş kalkar, ortada akar, yerine süzülerek iner; arkasında sönen bir iz bırakır
function yildizUcur(sx, sy, tx, ty, sure) {
  const u = document.createElementNS(NS, 'svg');
  u.setAttribute('viewBox', '0 0 24 24'); u.classList.add('ucan'); u.innerHTML = `<path d="${YILDIZ}"/>`;
  u.style.transform = `translate(${sx - 13}px,${sy - 13}px) scale(1.1)`; // ilk karede köşede görünmesin
  panel.appendChild(u);
  const dx = tx - sx, dy = ty - sy, L = Math.hypot(dx, dy), nx = -dy / L, ny = dx / L, yan = Math.min(90, L * .3);
  const c1 = [sx + dx * .1 + nx * yan, sy + dy * .1 + ny * yan], c2 = [sx + dx * .7 + nx * yan * .7, sy + dy * .7 + ny * yan * .7];
  const bez = t => { const m = 1 - t; return [0, 1].map(k => m * m * m * [sx, sy][k] + 3 * m * m * t * c1[k] + 3 * m * t * t * c2[k] + t * t * t * [tx, ty][k]); };
  const kolay = t => -(Math.cos(Math.PI * t) - 1) / 2;
  return new Promise(bitti => {
    const t0 = performance.now(); let onceki = null;
    function kare(simdi) {
      const t = Math.min(1, (simdi - t0) / sure), e = kolay(t), [x, y] = bez(e), olcek = 1.1 - .7 * e;
      u.style.transform = `translate(${x - 13}px,${y - 13}px) rotate(${e * 120}deg) scale(${olcek})`;
      if (onceki) { // iz: iki kare arası boşluk kalmasın diye ara noktalar
        const adim = Math.max(1, Math.round(Math.hypot(x - onceki[0], y - onceki[1]) / 2.5));
        for (let k = 1; k <= adim; k++) iz(onceki[0] + (x - onceki[0]) * k / adim, onceki[1] + (y - onceki[1]) * k / adim, olcek);
      }
      onceki = [x, y];
      if (t < 1) requestAnimationFrame(kare);
      else { u.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 220, fill: 'forwards' }).finished.then(() => u.remove()); bitti(); }
    }
    requestAnimationFrame(kare);
  });
}
function iz(x, y, olcek) {
  const p = document.createElement('i'); p.className = 'kuyruk';
  const r = 4 + 5 * olcek;
  p.style.cssText = `left:${x}px;top:${y}px;width:${r}px;height:${r}px`;
  panel.appendChild(p);
  p.animate([{ opacity: .32, scale: 1 }, { opacity: 0, scale: .2 }], { duration: 700, easing: 'cubic-bezier(.3,0,.6,1)', fill: 'forwards' }).finished.then(() => p.remove());
  if (Math.random() < .03) { // arada kopan küçük kıvılcım
    const k = document.createElement('i'); k.className = 'kuyruk'; const a = Math.random() * 6.28, d = 8 + Math.random() * 14;
    k.style.cssText = `left:${x}px;top:${y}px;width:3px;height:3px`; panel.appendChild(k);
    k.animate([{ opacity: .9, transform: 'translate(0,0)' }, { opacity: 0, transform: `translate(${Math.cos(a) * d}px,${Math.sin(a) * d}px)` }], { duration: 900, easing: 'cubic-bezier(.2,.7,.3,1)', fill: 'forwards' }).finished.then(() => k.remove());
  }
}

// arka plandaki sönük yıldız alanı
(function alan() {
  const cv = $('.gokyuzu canvas'), ctx = cv.getContext('2d');
  let W, H, noktalar = [];
  let tohum = 7; const rnd = () => ((tohum = (tohum * 16807) % 2147483647) / 2147483647);
  function boyut() {
    [W, H] = olcu(); const d = devicePixelRatio || 1;
    cv.width = W * d; cv.height = H * d; ctx.setTransform(d, 0, 0, d, 0, 0);
    tohum = 7; noktalar = Array.from({ length: 90 }, () => ({ x: rnd() * W, y: rnd() * H, r: rnd() < .12 ? 1.1 : .55 + rnd() * .4, a: .12 + rnd() * .4, h: rnd() * 6.28, s: .4 + rnd() * 1.2 }));
  }
  boyut(); window.addEventListener('resize', boyut); window.__alanBoyut = boyut;
  setInterval(() => {
    if (!document.body.classList.contains('acik')) return;
    const t = performance.now() / 1000;
    ctx.clearRect(0, 0, W, H);
    for (const n of noktalar) {
      ctx.globalAlpha = n.a * (.65 + .35 * Math.sin(t * n.s + n.h));
      ctx.fillStyle = '#ffeadb'; ctx.beginPath(); ctx.arc(n.x, n.y, n.r, 0, 6.283); ctx.fill();
    }
  }, 66);
})();
function tarihYaz() { $('.gokyuzu .tarih').textContent = `${new Date().getDate()} ${T('ay')[new Date().getMonth()]}`; }


// ---- bildirim kartı jestleri ----
function kaldir(sar, el, yon) {
  const w = el.offsetWidth;
  el.animate([{ transform: el.style.transform || 'none', opacity: getComputedStyle(el).opacity }, { transform: `translateX(${yon * (w + 60)}px) rotate(${yon * 6}deg)`, opacity: 0 }],
    { duration: 380, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'forwards' }).finished.then(() => {
    sar.classList.remove('gir'); setTimeout(() => { sar.remove(); sonraGuncelle(); bosNot(); }, 560);
    gonder({ t: 'notKaldir', id: sar.dataset.id });
  });
}
function sonraya(sar, el) {
  el.classList.add('goruldu');
  const kutu = $('.sonra'); kutu.classList.add('var');
  const pr = panel.getBoundingClientRect(), r = el.getBoundingClientRect();
  const hedef = $('.sonra .bas em').getBoundingClientRect();
  const kopya = el.cloneNode(true); kopya.classList.add('ucan-kart');
  Object.assign(kopya.style, { left: r.left - pr.left + 'px', top: r.top - pr.top + 'px', width: r.width + 'px', margin: 0, transform: 'none', opacity: 1 });
  panel.appendChild(kopya);
  el.style.visibility = 'hidden';
  const dx = hedef.left - r.left - r.width / 2 + 8, dy = hedef.top - r.top - r.height / 2 + 8;
  kopya.animate([{ transform: 'none', opacity: 1 }, { transform: `translate(${dx * .4}px, ${dy * .3 - 30}px) scale(.6)`, opacity: .9, offset: .45 },
    { transform: `translate(${dx}px, ${dy}px) scale(.06)`, opacity: 0 }], { duration: 750, easing: 'cubic-bezier(.5,0,.25,1)' }).finished.then(() => {
    kopya.remove();
    const em = $('.sonra .bas em'); em.classList.remove('zipla'); void em.offsetWidth; em.classList.add('zipla');
  });
  sar.classList.remove('gir');
  setTimeout(() => { el.style.visibility = ''; el.style.transform = ''; $('.sonra .liste').prepend(sar); requestAnimationFrame(() => sar.classList.add('gir')); sonraGuncelle(); }, 560);
  sonraGuncelle(1);
  gonder({ t: 'sonra', id: sar.dataset.id, v: true }); setTimeout(bosNot, 600);
}
function geriAl(sar) {
  sar.classList.remove('gir');
  setTimeout(() => { $('.notlar').prepend(sar); requestAnimationFrame(() => sar.classList.add('gir')); sonraGuncelle(); bosNot(); }, 450);
  gonder({ t: 'sonra', id: sar.dataset.id, v: false });
}
function sonraGuncelle(ek = 0) {
  const liste = $('.sonra .liste'), n = liste.children.length + ek, kutu = $('.sonra');
  $('.sonra .bas em').textContent = n;
  kutu.classList.toggle('var', n > 0); if (!n) kutu.classList.remove('acik');
  $('.sonra .yigin').innerHTML = [...liste.querySelectorAll('.not')].slice(0, 4).map(k => {
    const im = k.querySelector('img'); return `<b style="${im ? `background-image:url('${im.src}')` : ''}"></b>`;
  }).join('');
}
$('.sonra .bas').addEventListener('click', () => $('.sonra').classList.toggle('acik'));

function jestler(el, n, anaEylem) {
  let x0 = 0, y0 = 0, dx = 0, t0 = 0, aktif = false, surukledi = false;
  el.addEventListener('pointerdown', e => {
    if (e.button !== 0) return;
    aktif = true; surukledi = false; x0 = e.clientX; y0 = e.clientY; dx = 0; t0 = performance.now();
  });
  window.addEventListener('pointermove', e => {
    if (!aktif) return;
    const mx = e.clientX - x0, my = e.clientY - y0;
    if (!surukledi && Math.abs(mx) > 7 && Math.abs(mx) > Math.abs(my) * 1.3) { surukledi = true; el.classList.add('surukle'); el.setPointerCapture?.(e.pointerId); }
    if (!surukledi) return;
    dx = mx;
    const w = el.offsetWidth;
    el.style.transform = `translateX(${dx}px) rotate(${dx / w * 5}deg)`;
    el.style.opacity = 1 - Math.min(.75, Math.abs(dx) / w);
  });
  window.addEventListener('pointerup', () => {
    if (!aktif) return; aktif = false;
    if (!surukledi) return;
    el.classList.remove('surukle');
    const hiz = Math.abs(dx) / (performance.now() - t0), w = el.offsetWidth;
    if (Math.abs(dx) > w * .32 || (hiz > .7 && Math.abs(dx) > 40)) kaldir(el.closest('.not-sar'), el, Math.sign(dx));
    else {
      el.animate([{ transform: el.style.transform, opacity: el.style.opacity }, { transform: `translateX(${-dx * .08}px)`, opacity: 1, offset: .6 }, { transform: 'none', opacity: 1 }], { duration: 520, easing: 'cubic-bezier(.22,1,.36,1)' });
      el.style.transform = ''; el.style.opacity = '';
    }
  });
  // touchpad ile yatay kaydırma
  let tekerX = 0, tekerZ;
  el.addEventListener('wheel', e => {
    if (Math.abs(e.deltaX) <= Math.abs(e.deltaY)) return;
    e.preventDefault();
    tekerX -= e.deltaX; const w = el.offsetWidth;
    el.style.transform = `translateX(${tekerX}px) rotate(${tekerX / w * 5}deg)`; el.style.opacity = 1 - Math.min(.75, Math.abs(tekerX) / w);
    clearTimeout(tekerZ);
    tekerZ = setTimeout(() => {
      if (Math.abs(tekerX) > w * .3) kaldir(el.closest('.not-sar'), el, Math.sign(tekerX));
      else { el.style.transform = ''; el.style.opacity = ''; }
      tekerX = 0;
    }, 140);
  }, { passive: false });
  // tekerleğe basma: sonraya bırak
  el.addEventListener('mousedown', e => { if (e.button === 1) e.preventDefault(); });
  el.addEventListener('auxclick', e => {
    if (e.button !== 1) return; e.preventDefault();
    const sar = el.closest('.not-sar');
    if (sar.parentElement.classList.contains('liste')) geriAl(sar); else sonraya(sar, el);
  });
  el.addEventListener('click', e => {
    if (surukledi) { surukledi = false; return; }
    goruldu(el);
    const sar = el.closest('.not-sar');
    if (sar.parentElement.classList.contains('liste')) { geriAl(sar); return; }
    const img = e.target.closest('.gorseller img');
    if (img) { anaEylem(+img.dataset.i); return; }
    anaEylem();
  });
}


// ================= Clauding'e bağlı kısım =================
const lb = $('.lightbox'), toastEl = $('.toast');
let lbListe = [], lbSira = 0, lbNot = null;
function toast(m) { toastEl.textContent = m; toastEl.classList.add('acik'); clearTimeout(toastEl._z); toastEl._z = setTimeout(() => toastEl.classList.remove('acik'), 2000); }

// görüntüleyici: pencere o an ekranın tamamına büyür (Clauding), kapanınca panele döner.
// Boyu değişen WebView2 yeni boyu ekrana getirene kadar eski bir kareyi sol üst köşede gösterir (süresi 30-400 ms
// arası değişiyor); bu arada ekranda ne olacağını biz seçiyoruz (Ömer 2026-12-08: "açılırken seğirme ... anlık kare"):
//  açılış: önce panel görüntüleyicinin zeminiyle kararır (küçük pencerede) → Clauding büyütür, o sırada yalnız panelin
//  yeri (zaten karanlık) görünür → sayfa büyük düzeni boyun değiştiği karede kurar (resize, yakalama aşaması) ve
//  panelin tepesine minik bir işaret rengi koyar → Clauding o rengi ekranda orada görünce pencerenin
//  tamamını açar ve "genisGoster" der → görsel belirir.
//  kapanış: görsel söner, zemin kalır → Clauding pencereyi panelin yerine kırpıp küçültür → sayfa küçük düzeni kurar,
//  birkaç kare bekler → zemin açılır, panel geri gelir.
let G = { pw: 404, ust: 0, alt: 0, yan: 0 }, genisIstek = false, genisZ = 0;
const KARART_MS = 160, BOY_BEKLE_MS = 110; // kapanışta küçük boyun ekrana gelmesi için (o arada panelin yeri karanlık)
const isaret = document.createElement('i'); isaret.className = 'genis-isaret'; document.body.appendChild(isaret);
const BUYUK = () => innerWidth > G.pw + 40;
function genisDuzen(v) {
  document.body.classList.toggle('genis', v);
  if (!v) document.body.classList.remove('genis-bekle');
  document.documentElement.style.setProperty('--pw', v ? G.pw + 'px' : '100vw');
  ['ust', 'alt', 'yan'].forEach((k) => document.documentElement.style.setProperty('--' + k, v ? G[k] + 'px' : '0px'));
  panelKonum(); sonPanel = '';
}
function kareSonra(ms, f) { const t0 = performance.now(); const d = () => (performance.now() - t0 >= ms ? f() : requestAnimationFrame(d)); requestAnimationFrame(d); }
// yakalama aşamasında: öteki resize dinleyicileri (gökyüzü, yıldızlar) paneli yeni düzende ölçsün
addEventListener('resize', () => {
  if (genisIstek && !document.body.classList.contains('genis') && BUYUK()) {
    genisDuzen(true); clearTimeout(genisZ);
    // işaret: panelin tepesinin ortasında, karartmanın üstünde; Clauding bunu ekranda orada görünce pencereyi açar
    const r = panel.getBoundingClientRect();
    isaret.style.left = Math.round(r.left + r.width / 2 - 3) + 'px'; isaret.style.top = Math.round(r.top + 4) + 'px';
    document.body.classList.add('genis-bekle');
  } else if (document.body.classList.contains('genis') && !BUYUK()) {
    genisDuzen(false); requestAnimationFrame(panelBildir);
    kareSonra(BOY_BEKLE_MS, () => { if (genisIstek) return; lb.classList.remove('karart'); setTimeout(() => { if (!genisIstek && !lb.classList.contains('karart')) lb.innerHTML = ''; }, 300); });
  }
}, true);
function lightbox(n, i = 0) {
  if (genisIstek) return;
  lbNot = n; lbListe = n.tur === 'video' ? [n.video] : n.gorseller; lbSira = i;
  lbCiz();
  genisIstek = true;
  lb.classList.add('karart');
  if (!host) { lb.classList.add('acik'); return; } // tarayıcıda önizleme: pencere yok, doğrudan aç
  // görsel kararma sürerken çözülür: büyük ekranda ilk karede hazır olsun (yoksa ekran bir an boş karanlık kalıyordu)
  const m = lb.querySelector('img, video');
  const hazir = !m ? null : m.tagName === 'IMG' ? m.decode().catch(() => {}) : new Promise((r) => { if (m.readyState >= 2) r(); else m.addEventListener('loadeddata', r, { once: true }); });
  Promise.all([bekle(KARART_MS), Promise.race([hazir, bekle(450)])]).then(() => { if (genisIstek) gonder({ t: 'genis', v: true }); });
  clearTimeout(genisZ); genisZ = setTimeout(() => { if (!document.body.classList.contains('genis')) lbBitir(); }, KARART_MS + 1500); // Clauding büyütmediyse
}
function lbBitir() { genisIstek = false; lb.classList.remove('acik', 'karart'); setTimeout(() => { if (!genisIstek) lb.innerHTML = ''; }, 300); }
function lbCiz() {
  const m = lbListe[lbSira]; if (!m) return;
  const video = lbNot.tur === 'video';
  lb.innerHTML = `${lbListe.length > 1 ? `<div class="lb-say">${lbSira + 1} / ${lbListe.length}</div><button class="lb-ok geri">‹</button><button class="lb-ok ileri">›</button>` : ''}
    ${video ? `<video src="${m.url}" autoplay loop controls playsinline></video>` : `<img src="${m.url}" draggable="false">`}
    <div class="lb-alt"><button data-e="uygulama">${T('uygulamada')}</button><button data-e="klasor">${T('klasorde')}</button></div>`;
}
function lbKapat() {
  if (!lb.classList.contains('acik')) return;
  if (!host) { lbBitir(); return; }
  lb.classList.remove('acik'); // görsel söner, zemin (karart) pencere küçülene kadar kalır
  setTimeout(() => { genisIstek = false; gonder({ t: 'genis', v: false }); }, 280);
}
lb.addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (b && b.classList.contains('lb-ok')) { lbSira = (lbSira + (b.classList.contains('ileri') ? 1 : -1) + lbListe.length) % lbListe.length; lbCiz(); return; }
  if (b && b.dataset.e) { gonder({ t: 'dosya', yol: lbListe[lbSira].yol, sec: b.dataset.e === 'klasor' }); if (b.dataset.e === 'uygulama') lbKapat(); return; }
  if (e.target.closest('img, video')) return;
  lbKapat();
});
document.addEventListener('keydown', (e) => {
  if (!lb.classList.contains('acik')) return;
  if (e.key === 'Escape') lbKapat();
  if (lbListe.length > 1 && (e.key === 'ArrowRight' || e.key === 'ArrowLeft')) { lbSira = (lbSira + (e.key === 'ArrowRight' ? 1 : -1) + lbListe.length) % lbListe.length; lbCiz(); }
});

function zamanYazi(ms) {
  const d = (Date.now() - ms) / 60000;
  if (d < 1) return T('simdi'); if (d < 60) return T('dkOnce', Math.floor(d)); if (d < 24 * 60) return T('saOnce', Math.floor(d / 60)); return T('dun');
}
setInterval(() => document.querySelectorAll('[data-zaman]').forEach((s) => (s.textContent = zamanYazi(+s.dataset.zaman))), 30000);

function goruldu(el) {
  if (el.classList.contains('goruldu')) return;
  el.classList.add('goruldu');
  gonder({ t: 'goruldu', id: el.closest('.not-sar').dataset.id });
}

// ---------- görevler (oturum başına iş: yüzde ya da adım) ----------
const gorevKutu = $('.gorevler');
let gorevler = []; // {id, el, veri, cikiyor}
const BOSLUK = 10, GENIS_H = 112, DAR_H = 184;
// a job with no percentage shows how long it has been running: "45 sn" in its first minute, then "12 dk", "1 sa 5 dk"
const belirsiz = (v) => v && !v.bitti && v.yuzde == null && !(v.adimlar > 0);
const gorevBas = (g) => (g.veri && g.veri.bas) || g.ilk;
function gecen(ms) {
  const s = Math.max(0, Math.floor(ms / 1000));
  if (s < 60) return [[s, T('sn')]];
  const m = Math.floor(s / 60);
  if (m < 60) return [[m, T('dk')]];
  return m % 60 ? [[Math.floor(m / 60), T('sa')], [m % 60, T('dk')]] : [[m / 60, T('sa')]];
}
const gecenHtml = (ms) => gecen(ms).map(([n, b]) => `${n}<small>${b}</small>`).join('');
const gecenYazi = (ms) => gecen(ms).map(([n, b]) => `${n} ${b}`).join(' ');
function sureYaz(g) {
  const y = g.el.querySelector('.yuzde'), ms = Date.now() - gorevBas(g), html = gecenHtml(ms);
  if (g.sureHtml === html && y.dataset.sure === '1') return false;
  g.sureHtml = html; y.dataset.sure = '1'; y.innerHTML = html; y.classList.toggle('uzun', gecen(ms).length > 1);
  return true;
}
// one timer for all of them: every second while one is in its first minute, otherwise when the next minute turns
let sureZ = 0;
function sureTazele() {
  clearTimeout(sureZ);
  let sonraki = Infinity, ipucuDegisti = false;
  for (const g of gorevler) {
    if (g.cikiyor || !belirsiz(g.veri)) continue;
    if (sureYaz(g) && ipucuNe && ipucuNe.dataset.g === g.id) ipucuDegisti = true;
    const ms = Math.max(0, Date.now() - gorevBas(g));
    sonraki = Math.min(sonraki, ms < 60000 ? 1000 - (ms % 1000) : 60000 - (ms % 60000));
  }
  if (ipucuDegisti) ipucuTazele();
  if (sonraki < Infinity) sureZ = setTimeout(sureTazele, sonraki + 15);
}
function yerlesim() {
  const aktif = gorevler.filter((g) => !g.cikiyor);
  const W = gorevKutu.clientWidth, tek = aktif.length % 2 === 1;
  let y = 0;
  aktif.forEach((g, idx) => {
    let x, w, h, genis;
    if (tek && idx === 0) { x = 0; w = W; h = GENIS_H; genis = true; }
    else { const k = tek ? idx - 1 : idx; w = (W - BOSLUK) / 2; h = DAR_H; x = k % 2 === 0 ? 0 : w + BOSLUK; genis = false; }
    Object.assign(g.el.style, { left: x + 'px', top: y + 'px', width: w + 'px', height: h + 'px' });
    g.el.classList.toggle('genis', genis); g.el.classList.toggle('dar', !genis);
    if (genis || (tek ? idx - 1 : idx) % 2 === 1 || idx === aktif.length - 1) y += h + BOSLUK;
  });
  gorevKutu.style.height = Math.max(0, y - (aktif.length ? BOSLUK : 0)) + 'px';
  document.body.classList.toggle('gorev-yok', aktif.length === 0);
  $('.ozet .sayi').textContent = aktif.length;
  $('.ozet .ne b').textContent = aktif.length ? T('isSuruyor') : T('isYok');
  tutamacCiz();
}
function gorevEl(v) {
  const el = document.createElement('div');
  el.className = 'gorev';
  const adimli = v.adimlar > 0 && (v.yuzde == null);
  const seg = adimli ? Array.from({ length: v.adimlar }, (_, i) => `<path class="seg" d="${yay(i, v.adimlar)}"/>`).join('') :
    `<circle class="iz" cx="50" cy="50" r="${R}"/><circle class="dolu" cx="50" cy="50" r="${R}" stroke-dasharray="${C}" stroke-dashoffset="${C}"/>`;
  el.innerHTML = `<div class="halka"><svg viewBox="0 0 100 100">${seg}</svg><div class="orta"><span class="yuzde"></span><svg class="yildiz" viewBox="0 0 24 24"><path d="${YILDIZ}"/></svg></div></div>
    <div class="metin"><div class="otr"></div><div class="bas"></div><div class="alt"></div></div>`;
  el.dataset.adimli = adimli ? '1' : '';
  return el;
}
function gorevGuncelle(g, v) {
  const el = g.el;
  if (!!v.adimlar !== !!g.veri?.adimlar || (v.adimlar && g.veri && v.adimlar !== g.veri.adimlar) || (el.dataset.adimli === '1') !== (v.adimlar > 0 && v.yuzde == null)) {
    const yeni = gorevEl(v); yeni.style.cssText = el.style.cssText; yeni.className = el.className; el.replaceWith(yeni); g.el = yeni;
  }
  g.veri = v;
  const e = g.el;
  e.title = v.baslik || ''; // the title shows 2 lines at most
  e.querySelector('.otr').textContent = v.oturum || '';
  e.querySelector('.bas').textContent = v.baslik || '';
  e.querySelector('.alt').textContent = v.bitti ? (v.alt || T('bitti')) : (v.alt || '');
  const yz = e.querySelector('.yuzde'), svg = e.querySelector('.halka svg');
  svg.classList.toggle('belirsiz', belirsiz(v));
  if (!belirsiz(v)) { delete yz.dataset.sure; yz.classList.remove('uzun'); g.sureHtml = null; }
  if (e.dataset.adimli === '1') {
    const a = Math.min(v.adim || 0, v.adimlar);
    e.querySelectorAll('.seg').forEach((s, i) => { s.classList.toggle('on', i < a || v.bitti); s.classList.toggle('su', i === a && !v.bitti); });
    e.querySelector('.yuzde').innerHTML = `${Math.min(a + (v.bitti ? 0 : 1), v.adimlar)}<small>/${v.adimlar}</small>`;
  } else if (v.yuzde != null) {
    e.querySelector('.dolu').style.strokeDashoffset = C * (1 - Math.min(1, (v.bitti ? 100 : v.yuzde) / 100));
    e.querySelector('.yuzde').innerHTML = `${Math.round(v.bitti ? 100 : v.yuzde)}<small>%</small>`;
  } else {
    // yüzdesi olmayan iş: kısa bir yay yavaşça döner, ortada geçen süre
    e.querySelector('.dolu').style.strokeDashoffset = C * .78;
    if (!v.bitti) sureYaz(g);
  }
  e.classList.toggle('bitti', !!v.bitti);
}
function gorevAl(v, anim) {
  let g = gorevler.find((x) => x.id === v.id);
  if (g && g.cikiyor) return;
  if (!g) {
    g = { id: v.id, el: gorevEl(v), veri: null, ilk: Date.now() };
    gorevKutu.appendChild(g.el); gorevler.push(g);
    const tr = g.el.style.transition; g.el.style.transition = 'none';
    yerlesim(); g.el.getBoundingClientRect(); g.el.style.transition = tr;
    if (anim) g.el.animate([{ opacity: 0, transform: 'scale(.86)', filter: 'blur(6px)' }, { opacity: 1, transform: 'none', filter: 'blur(0)' }], { duration: 750, easing: 'cubic-bezier(.22,1,.36,1)' });
  }
  gorevGuncelle(g, v);
  tutamacCiz(); // yerlesim() above ran before the job had its data: draw the handle's rings again
  sureTazele();
  if (v.bitti) gorevBitir(g, anim);
}
const bekle = (ms) => new Promise((r) => setTimeout(r, ms));
async function gorevBitir(g, anim) {
  if (g.cikiyor) return;
  g.cikiyor = true;
  if (!anim || !document.body.classList.contains('acik')) { // panel kapalıyken uçuş yok: yıldız sessizce yerine
    g.el.remove(); gorevler = gorevler.filter((x) => x !== g); yerlesim(); yildizEkle(g.veri, false); return;
  }
  await bekle(1500);
  const cik = yildizaUcur(g.el, g.veri);
  await bekle(120);
  yerlesim();
  await cik;
  g.el.remove();
  gorevler = gorevler.filter((x) => x !== g);
}
function gorevSil(id) {
  const g = gorevler.find((x) => x.id === id); if (!g || g.cikiyor) return;
  g.cikiyor = true; yerlesim();
  g.el.animate([{ opacity: 1 }, { opacity: 0, transform: 'scale(.92)' }], { duration: 400, fill: 'forwards' }).finished.then(() => { g.el.remove(); gorevler = gorevler.filter((x) => x !== g); });
}
// biten iş yıldıza dönüşüp takımyıldıza uçar
function yildizaUcur(el, v) {
  const pr = panel.getBoundingClientRect(), gr = gokyuzu.getBoundingClientRect();
  const h = el.querySelector('.halka').getBoundingClientRect();
  const i = yildizlar.length, [hx, hy] = konum(i);
  const tx = gr.left - pr.left + hx, ty = gr.top - pr.top + hy;
  const sx = h.left - pr.left + h.width / 2, sy = h.top - pr.top + h.height / 2;
  const y = yildizEl(yildizVerisi(v), i); y.bekliyor = true; y.el.classList.add('bekliyor'); yildizlar.push(y);
  const SURE = 1500;
  setTimeout(() => yildizlar[i] === y && bagCiz(i, SURE * .55), SURE * .45);
  yildizUcur(sx, sy, tx, ty, SURE).then(() => {
    if (yildizlar[i] !== y) return;
    y.bekliyor = false; golgeSil(i); tutus(y); siraGuncelle(); yildizMetni();
  });
  return el.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(.9)', filter: 'blur(8px)' }], { duration: 600, easing: 'cubic-bezier(.22,1,.36,1)', fill: 'forwards' }).finished;
}
const yildizVerisi = (v) => ({ baslik: v.baslik, oturum: v.oturum, sure: v.sure || 10, saat: v.saat });
function yildizEkle(v, anim) {
  const i = yildizlar.length;
  const y = yildizEl(yildizVerisi(v), i); yildizlar.push(y);
  if (anim) tutus(y);
  cizgileriCiz(); yildizMetni();
}

// ---------- notlar (Claude'un sana gösterdikleri) ----------
const IKON = {
  dosya: '<svg viewBox="0 0 24 24"><path d="M6 3h8l4 4v14H6z M14 3v4h4"/></svg>',
  link: '<svg viewBox="0 0 24 24"><path d="M10 14a4 4 0 0 0 6 0l3-3a4 4 0 0 0-6-6l-1 1 M14 10a4 4 0 0 0-6 0l-3 3a4 4 0 0 0 6 6l1-1"/></svg>',
  metin: '<svg viewBox="0 0 24 24"><path d="M5 6h14M5 11h14M5 16h9"/></svg>',
};
function notEl(n) {
  const el = document.createElement('div');
  el.className = `not seviye-${n.seviye === 'bilgi' ? 'bilgi' : 'bak'}${n.goruldu ? ' goruldu' : ''}`;
  let govde = '';
  if (n.tur === 'video') govde = `<div class="video"><video src="${n.video.url}" autoplay loop muted playsinline></video><span class="oynat">${T('buyut')}</span></div>`;
  if (n.tur === 'gorsel') govde = `<div class="gorseller">${n.gorseller.slice(0, 4).map((g, i) => `<img src="${g.url}" data-i="${i}" loading="lazy" draggable="false">`).join('')}</div>`;
  if (n.tur === 'link') govde = `<div class="link"><span class="ikon">${IKON.link}</span><span class="alan">${kac(alanAdi(n.link))}</span><span class="ok">↗</span></div>`;
  const yeni = n.seviye !== 'bilgi' ? '<span class="yeni"></span>' : '';
  const ust = `<div class="ust"><span class="otr">${kac(n.oturum || 'Claude')}</span><span data-zaman="${n.zaman}">${zamanYazi(n.zaman)}</span></div>`;
  if (n.tur === 'dosya') {
    el.innerHTML = `${ust}<div class="sira" style="margin-top:7px"><span class="ikon">${IKON.dosya}</span><div style="min-width:0"><div class="bas" style="margin:0">${yeni}${kac(n.baslik)}</div><div class="alt">${kac(n.dosya.ad)}</div></div></div>${n.metin ? `<div class="metin-tam">${kac(n.metin)}</div>` : ''}`;
  } else {
    el.innerHTML = `${ust}<div class="bas">${yeni}${kac(n.baslik)}</div>${n.metin ? `<div class="metin-tam">${kac(n.metin)}</div>` : ''}${n.tur === 'gorsel' && n.gorseller.length > 4 ? `<div class="alt">${T('gorsel', n.gorseller.length)}</div>` : ''}${govde}`;
  }
  el.addEventListener('mouseenter', () => goruldu(el));
  const ana = (i) => {
    if (n.tur === 'video') lightbox(n);
    else if (n.tur === 'gorsel') lightbox(n, typeof i === 'number' ? i : 0);
    else if (n.tur === 'link') gonder({ t: 'adres', url: n.link });
    else if (n.tur === 'dosya') gonder({ t: 'dosya', yol: n.dosya.yol, sec: true });
  };
  jestler(el, n, ana);
  return el;
}
function alanAdi(u) { try { const x = new URL(u); return x.host.replace(/^www\./, '') + (x.pathname.length > 1 ? x.pathname : ''); } catch { return u; } }
function notAl(n, anim) {
  const eski = document.querySelector(`.not-sar[data-id="${CSS.escape(n.id)}"]`);
  const sar = document.createElement('div');
  sar.className = 'not-sar'; sar.dataset.id = n.id;
  const ic = document.createElement('div'); ic.className = 'not-ic';
  const el = notEl(n); ic.appendChild(el); sar.appendChild(ic);
  if (eski) { eski.replaceWith(sar); sar.classList.add('gir', 'aninda'); return; }
  (n.sonra ? $('.sonra .liste') : $('.notlar')).prepend(sar);
  bosNot();
  if (!anim) { sar.classList.add('gir', 'aninda'); return; }
  requestAnimationFrame(() => requestAnimationFrame(() => sar.classList.add('gir')));
  if (n.seviye !== 'bilgi') setTimeout(() => el.classList.add('parla'), 80);
  el.animate([{ opacity: 0, transform: 'translateY(-14px) scale(.97)' }, { opacity: 1, transform: 'none' }], { duration: 700, easing: 'cubic-bezier(.22,1,.36,1)' });
  $('.notlar').scrollTo({ top: 0, behavior: 'smooth' });
}
function notSil(id) {
  const sar = document.querySelector(`.not-sar[data-id="${CSS.escape(id)}"]`); if (!sar) return;
  sar.classList.remove('gir'); setTimeout(() => { sar.remove(); sonraGuncelle(); bosNot(); }, 560);
}
function bosNot() {
  const k = $('.notlar'), var_ = k.querySelector('.not-sar'), b = k.querySelector('.bos-not');
  if (!var_ && !b) k.insertAdjacentHTML('beforeend', `<div class="bos-not">${T('bosNot')}</div>`);
  if (var_ && b) b.remove();
}

// ---------- kapalıyken kenardaki tutamaç ----------
let okunmamis = 0;
function tutamacCiz() {
  const kutu = $('.tutamac .halkalar');
  const aktif = gorevler.filter((g) => !g.cikiyor && g.veri);
  kutu.innerHTML = aktif.slice(0, 6).map((g) => {
    const v = g.veri, oran = v.bitti ? 1 : v.yuzde != null ? v.yuzde / 100 : v.adimlar ? (v.adim || 0) / v.adimlar : .22;
    return `<svg viewBox="0 0 100 100" data-g="${kac(g.id)}"><circle class="iz" cx="50" cy="50" r="${R}"/><circle class="dolu" cx="50" cy="50" r="${R}" stroke-dasharray="${C}" style="stroke-dashoffset:${C * (1 - oran)}"/></svg>`;
  }).join('');
  const r = $('.tutamac .rozet'); r.textContent = okunmamis; r.classList.toggle('var', okunmamis > 0);
  boyBildir();
  ipucuTazele();
}
let sonBoy = 0, sonY = 0;
function boyBildir() {
  if (!document.body.classList.contains('kapali')) return;
  const r = $('.tutamac').getBoundingClientRect();
  const h = Math.ceil(r.height), y = Math.max(0, r.top);
  if (h !== sonBoy || Math.abs(y - sonY) > .5) { sonBoy = h; sonY = y; gonder({ t: 'tutamacBoy', h, y }); }
  tutamacKonum();
}
addEventListener('resize', () => { sonBoy = 0; boyBildir(); });
// tutamaç: tıkla = aç; yukarı-aşağı sürükle = yerini değiştir (panel de oranın ortasından açılır, yeri Clauding saklar)
let tutOran = .5, surukleme = null;
function tutamacKonum() {
  const t = $('.tutamac'), h = t.offsetHeight || 40;
  const y = Math.max(h / 2 + 4, Math.min(innerHeight - h / 2 - 4, tutOran * innerHeight));
  document.documentElement.style.setProperty('--tutY', y + 'px');
}
$('.tutamac').addEventListener('pointerdown', (e) => {
  if (e.button !== 0) return;
  surukleme = { y0: e.clientY, oran0: tutOran, oynadi: false };
  $('.tutamac').setPointerCapture(e.pointerId);
});
$('.tutamac').addEventListener('pointermove', (e) => {
  if (!surukleme) return;
  const dy = e.clientY - surukleme.y0;
  if (!surukleme.oynadi && Math.abs(dy) < 5) return;
  if (!surukleme.oynadi) { surukleme.oynadi = true; ipucuGizle(); document.body.classList.add('surukle'); }
  tutOran = Math.max(0, Math.min(1, surukleme.oran0 + dy / innerHeight));
  tutamacKonum(); boyBildir();
});
$('.tutamac').addEventListener('pointerup', () => {
  if (!surukleme) return;
  const s = surukleme; surukleme = null; document.body.classList.remove('surukle');
  if (s.oynadi) { tutamacKonum(); tutOran = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--tutY')) / innerHeight; gonder({ t: 'tutamacYer', oran: +tutOran.toFixed(4) }); return; }
  ipucuGizle(); gonder({ t: 'ac' });
});
addEventListener('resize', tutamacKonum);

// açık panel tutamacın hizasına ortalanır; üstte ya da altta yer yoksa ekrana sığacak kadar kayar
function panelKonum() {
  const ust = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--ust')) || 0;
  const alt = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--alt')) || 0;
  const alan = innerHeight - ust - alt, h = Math.min(panel.offsetHeight, alan);
  const merkez = ust + tutOran * alan;
  const y = Math.max(ust, Math.min(ust + alan - h, merkez - h / 2));
  panel.style.top = Math.round(y) + 'px';
}

// halkanın ya da sayacın üstüne gelince: neye ait olduğu, tutamacın solunda (Clauding pencerenin o kısmını da gösterir)
const ipucuEl = document.createElement('div'); ipucuEl.className = 'tut-ipucu'; document.body.appendChild(ipucuEl);
let ipucuNe = null, ipucuSira = 0;
function ipucuGoster(hedef, yenile = false) {
  let html = '';
  if (hedef.dataset.g) {
    const g = gorevler.find((x) => x.id === hedef.dataset.g); if (!g || !g.veri) return ipucuGizle();
    const v = g.veri;
    const ilerleme = v.yuzde != null ? `<em>${Math.round(v.yuzde)}%</em>` : v.adimlar ? `<em>${Math.min((v.adim || 0) + 1, v.adimlar)}/${v.adimlar}</em>` : `<em>${gecenYazi(Date.now() - gorevBas(g))}</em>`;
    html = `<span class="otr">${kac(v.oturum || 'Claude')}</span><b>${kac(v.baslik || '')}</b><span class="ayr">${ilerleme}${kac(v.alt || T('suruyor'))}</span>`;
  } else {
    const son = [...document.querySelectorAll('.notlar .not:not(.goruldu) .bas')].slice(0, 3).map((b) => `<span class="ayr">${kac(b.textContent)}</span>`).join('');
    html = `<b>${T('yeniKart', okunmamis)}</b>${son}`;
  }
  const acikti = ipucuEl.classList.contains('acik');
  if (ipucuNe === hedef && acikti && !yenile) return;
  const sira = ++ipucuSira;
  // going straight from one ring to the next: hide the old box (window region first) before the new one is drawn,
  // so no frame shows the new box cut to the old one's shape
  if (acikti && !yenile) gonder({ t: 'ipucu', v: false });
  ipucuNe = hedef;
  ipucuEl.classList.toggle('yenile', yenile); // a progress update on the ring under the mouse: no fade-in again
  ipucuEl.style.visibility = yenile ? '' : 'hidden';
  // measure at the left edge: left where the previous box was, a longer text would wrap to the narrower space there
  // and the box would grow again once moved (the window region was cut to the wrong size: Ömer's "second tooltip is broken")
  ipucuEl.style.left = '0px'; ipucuEl.style.top = '0px';
  ipucuEl.innerHTML = html; ipucuEl.classList.add('acik');
  const t = $('.tutamac').getBoundingClientRect(), h = hedef.getBoundingClientRect(), r = ipucuEl.getBoundingClientRect();
  const sol = document.body.classList.contains('sol');
  const x = sol ? t.right + 8 : t.left - 8 - r.width;
  const y = Math.max(4, Math.min(innerHeight - r.height - 4, h.top + h.height / 2 - r.height / 2));
  ipucuEl.style.left = x + 'px'; ipucuEl.style.top = y + 'px';
  const bildir = () => { if (sira === ipucuSira && ipucuEl.classList.contains('acik')) gonder({ t: 'ipucu', v: true, x: Math.floor(x), y: Math.floor(y), w: Math.ceil(r.width), h: Math.ceil(r.height) }); };
  // draw the box first, open the window region a frame later (an opened region never shows a stale frame)
  requestAnimationFrame(() => { if (sira !== ipucuSira) return; ipucuEl.style.visibility = ''; requestAnimationFrame(bildir); });
}
function ipucuGizle() {
  if (!ipucuEl.classList.contains('acik')) return;
  const sira = ++ipucuSira;
  ipucuNe = null; gonder({ t: 'ipucu', v: false }); // region first, then the box goes (no frame of an empty box)
  requestAnimationFrame(() => { if (sira === ipucuSira) ipucuEl.classList.remove('acik'); });
}
// the handle's rings are redrawn on every progress update: keep the open box on the same job, with its new numbers
function ipucuTazele() {
  if (!ipucuNe || !ipucuEl.classList.contains('acik')) return;
  const yeni = ipucuNe.dataset.g ? $(`.tutamac svg[data-g="${CSS.escape(ipucuNe.dataset.g)}"]`) : ipucuNe.classList.contains('var') ? ipucuNe : null;
  if (yeni && document.body.classList.contains('kapali')) ipucuGoster(yeni, true); else ipucuGizle();
}
$('.tutamac').addEventListener('pointerover', (e) => { const h = e.target.closest('svg[data-g], .rozet.var'); if (h) ipucuGoster(h); else ipucuGizle(); });
$('.tutamac').addEventListener('pointerleave', ipucuGizle);

// açıkken panelin kapladığı dikdörtgen: Clauding pencereyi buna kırpar (içerik değiştikçe her karede)
let sonPanel = '';
function panelBildir() {
  panelKonum();
  if (!document.body.classList.contains('acik') || document.body.classList.contains('genis')) return;
  const r = panel.getBoundingClientRect(), n = $('.notlar');
  n.classList.toggle('tasiyor', n.scrollHeight > n.clientHeight + 1);
  const anahtar = `${Math.round(r.top)}:${Math.ceil(r.height)}`;
  if (anahtar !== sonPanel) { sonPanel = anahtar; gonder({ t: 'panelBoy', y: Math.round(r.top), h: Math.ceil(r.height) }); }
}
new ResizeObserver(() => panelBildir()).observe(panel);
$('.kapat').addEventListener('click', () => gonder({ t: 'kapat' }));

// ---------- Clauding'den gelenler ----------
function metinleriYaz() {
  document.documentElement.lang = DIL;
  $('.gokyuzu .bos').textContent = T('bosGok');
  $('.bolum h3').textContent = T('gosterdiklerim');
  $('.ipucu').innerHTML = T('ipucu');
  $('.sonra .bas span').textContent = T('sonra');
  $('.kapat').title = T('kapat');
  tarihYaz(); yildizMetni(); yerlesim();
  const b = $('.notlar .bos-not'); if (b) b.textContent = T('bosNot');
}
// Clauding pencereyi kenardan kırparak açar; panel aynı eğriyle kayar (açılışta önce sayfa başlar, kapanışta pencere).
// Açılışta panel önce yerinde çizilir (pencere o sırada yalnız 2 px'lik kenar sütununu gösterir, panel görünmez) ve o
// sütuna minik bir işaret konur; Clauding işareti ekranda görünce (panel çizilmiş, ekranda) "kayBasla" der, kayma o
// zaman başlar. Yoksa panel ilk kez dışarıdan girerken henüz çizilmemiş oluyor (görünür alanın dışı çizilmez), pencere
// 40-50 ms boş koyu bir panel açıyordu (2026-12-08 ölçümü).
let kayAnim = null, kayBekle = null;
const kayIsaret = document.createElement('i'); kayIsaret.className = 'kay-isaret'; document.body.appendChild(kayIsaret);
function kay(v, ms) {
  if (kayAnim) { kayAnim.cancel(); kayAnim = null; }
  kayBekle = null;
  const yon = document.body.classList.contains('sol') ? -1 : 1;
  if (v === 'gir') {
    let n = 0;
    const bas = () => {
      if (innerWidth < 200 && n++ < 40) return requestAnimationFrame(bas); // pencere daha tutamaç boyunda
      kayBekle = { yon, ms };
      const r = panel.getBoundingClientRect(), y = Math.round(r.top + Math.min(r.height, innerHeight - r.top) / 2);
      kayIsaret.style.top = y + 'px'; document.body.classList.add('kay-bekle');
      requestAnimationFrame(() => gonder({ t: 'kayIsaret', y }));
    };
    requestAnimationFrame(bas);
  } else {
    kayAnim = panel.animate([{ transform: 'none' }, { transform: `translateX(${yon * panel.offsetWidth}px)` }], { duration: ms, easing: 'cubic-bezier(.32, 0, .67, 0)', fill: 'forwards' });
  }
}
function mod(m) {
  if (kayAnim && m === 'kapali') { kayAnim.cancel(); kayAnim = null; }
  if (m === 'kapali') document.body.classList.remove('kay-bekle');
  document.body.classList.toggle('acik', m === 'acik');
  document.body.classList.toggle('kapali', m !== 'acik');
  if (m === 'acik') { ipucuGizle(); sonPanel = ''; okunmamis = 0; requestAnimationFrame(() => { window.__alanBoyut && window.__alanBoyut(); yerlestir(); yerlesim(); panelBildir(); }); }
  else { lb.classList.remove('acik', 'karart'); lb.innerHTML = ''; genisIstek = false; tutamacCiz(); sonBoy = 0; requestAnimationFrame(boyBildir); }
}
function durumAl(d) {
  if (typeof d.tutamacOran === 'number') { tutOran = Math.max(0, Math.min(1, d.tutamacOran)); tutamacKonum(); }
  DIL = d.dil === 'en' ? 'en' : 'tr';
  document.body.classList.toggle('sol', d.kenar === 'sol');
  // baştan çiz
  gorevler.forEach((g) => g.el.remove()); gorevler = [];
  yildizlar.forEach((y) => y.el.remove()); yildizlar = [];
  document.querySelectorAll('.not-sar').forEach((s) => s.remove());
  (d.yildizlar || []).forEach((v) => { const y = yildizEl(yildizVerisi(v), yildizlar.length); yildizlar.push(y); });
  cizgileriCiz();
  (d.gorevler || []).forEach((v) => gorevAl(v, false));
  (d.notlar || []).slice().sort((a, b) => a.zaman - b.zaman).forEach((n) => notAl(n, false));
  okunmamis = d.okunmamis || 0;
  sonraGuncelle(); bosNot(); metinleriYaz();
  mod(d.acik ? 'acik' : 'kapali');
}
const isle = (m) => {
  switch (m.t) {
    case 'durum': durumAl(m); break;
    case 'mod': mod(m.v); break;
    case 'gorev': gorevAl(m.g, true); break;
    case 'gorevSil': gorevSil(m.id); break;
    case 'not': notAl(m.n, true); if (!document.body.classList.contains('acik')) { okunmamis++; tutamacCiz(); } break;
    case 'kay': kay(m.v, m.ms); break;
    case 'kayBasla': document.body.classList.remove('kay-bekle');
      if (kayBekle) {
        const { yon, ms } = kayBekle; kayBekle = null;
        kayAnim = panel.animate([{ transform: `translateX(${yon * panel.offsetWidth}px)` }, { transform: 'none' }], { duration: ms, easing: 'cubic-bezier(.25, 1, .5, 1)' });
        // Clauding işaretin ekrandan kalktığını görünce pencereyi aynı eğriyle açar
      }
      break;
    case 'toast': toast(T(m.k) || m.k); break;
    case 'notSil': notSil(m.id); break;
    case 'genisGoster': document.body.classList.remove('genis-bekle'); if (genisIstek) lb.classList.add('acik'); break;
    case 'genisYer': G = { pw: m.pw, ust: m.ust, alt: m.alt, yan: m.yan }; if (document.body.classList.contains('genis')) genisDuzen(true); break;
    case 'yeniGun': yildizlar.forEach((y) => y.el.remove()); yildizlar = []; cizgileriCiz(); yildizMetni(); tarihYaz(); break;
  }
};
if (host) host.addEventListener('message', (e) => isle(e.data));
window.__isle = isle; // tarayıcıda önizleme/test için
metinleriYaz(); bosNot();
gonder({ t: 'hazir' });
if (!host) mod('acik');
