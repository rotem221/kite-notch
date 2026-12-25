// The motion of Kitte's web page: the film's four parts, the kite on its
// string, the cards you can throw, and the question in the notch.
{
  const $ = (s, el = document) => el.querySelector(s), $$ = (s, el = document) => [...el.querySelectorAll(s)];
  const still = window.still;   // from common.js: the Mac's setting, or the one on this page

  // Every film and card has a version for the Mac and one for Windows.
  const dressed = $$('[data-src]'), pick = $$('#pick button');
  for (const e of dressed) e.both = { mac: { src: e.getAttribute('src'), poster: e.poster, label: e.getAttribute('aria-label') }, win: { src: e.dataset.src, poster: e.dataset.poster, label: e.dataset.label } };
  const dress = () => {
    const os = document.documentElement.dataset.os;
    pick.forEach(b => { const on = b.dataset.os === os; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); });
    for (const e of dressed) { const own = e.both[os]; if (e.getAttribute('src') === own.src) continue; if (own.poster) e.poster = own.poster; if (own.label) e.setAttribute('aria-label', own.label); e.src = own.src; }
  };
  dress();
  const change = os => { if (document.documentElement.dataset.os === os) return; document.documentElement.dataset.os = os; try { localStorage.setItem('kitte-computer', os); } catch {} dress(); dispatchEvent(new Event('computer')); dispatchEvent(new Event('resize')); };
  pick.forEach(b => b.addEventListener('click', () => change(b.dataset.os)));

  // The four parts play one after the other while they can be seen.
  const parts = $$('.screen video'), tabs = $$('.deck .tabs button'), pause = $('#pause');
  let now = 0, wanted = !still.matches, seen = false;
  const sync = () => {
    parts.forEach((v, i) => { if (i === now && wanted && seen && !$('#film').open) v.play().catch(() => {}); else v.pause(); });
    pause.classList.toggle('off', !wanted);
    pause.setAttribute('aria-label', wanted ? pause.dataset.pause : pause.dataset.play);
  };
  const show = i => {
    now = i;
    parts.forEach((v, j) => { v.classList.toggle('on', j === i); if (j === i || j === (i + 1) % parts.length) v.preload = 'auto'; });
    tabs.forEach((b, j) => { b.classList.toggle('on', j === i); j === i ? b.setAttribute('aria-current', 'true') : b.removeAttribute('aria-current'); });
    parts[i].currentTime = 0;
    sync();
  };
  tabs.forEach((b, i) => b.addEventListener('click', () => { wanted = true; show(i); }));
  parts.forEach((v, i) => v.addEventListener('ended', () => i === now && show((i + 1) % parts.length)));
  addEventListener('computer', () => show(0));
  pause.addEventListener('click', () => { wanted = !wanted; sync(); });
  new IntersectionObserver(([e]) => { seen = e.isIntersecting; sync(); }, { threshold: .2 }).observe($('#stage'));

  // The four sentences further down, each with its own short film. The page
  // holds still there, and scrolling goes through them one by one.
  {
    const films = $$('.more video'), items = $$('.more li'), hold = $('#more-pause'), part = $('.more'), track = $('.track'), stay = $('.stay');
    let roll = false;
    let at = 0, on = !still.matches, near = false;
    const play = () => {
      films.forEach((v, i) => { if (i === at && on && near && !$('#film').open) v.play().catch(() => {}); else v.pause(); });
      hold.classList.toggle('off', !on);
      hold.setAttribute('aria-label', on ? hold.dataset.pause : hold.dataset.play);
    };
    const turn = i => {
      at = i;
      films.forEach((v, j) => { v.classList.toggle('on', j === i); v.classList.toggle('past', j < i); if (j === i || j === (i + 1) % films.length) v.preload = 'auto'; });
      items.forEach((l, j) => { l.classList.toggle('on', j === i); l.classList.toggle('past', roll && j < i); $('button', l).setAttribute('aria-pressed', j === i); if (!roll) l.style.setProperty('--p', on ? 0 : 1); });
      if (films[i].readyState) films[i].currentTime = 0;
      play();
    };
    // How far through the four the reader has scrolled: 2.5 is half way through the third.
    const room = () => track.offsetHeight - stay.offsetHeight, top = () => track.getBoundingClientRect().top;
    const follow = () => {
      if (!roll) return;
      const n = Math.max(0, Math.min(3.999, -top() / room() * 4)), i = Math.floor(n);
      if (i !== at) turn(i);
      items.forEach((l, j) => l.style.setProperty('--p', Math.max(0, Math.min(1, n - j))));
    };
    // Only where all of it fits in the window, and not for whoever asked for less motion.
    const fit = () => {
      const was = roll;
      part.classList.add('roll');
      roll = !still.matches && [...stay.children].reduce((h, e) => h + e.offsetHeight, 0) + 64 + 60 < innerHeight;
      part.classList.toggle('roll', roll);
      films.forEach(v => { v.loop = roll; });
      if (was !== roll) turn(at);
      follow();
    };
    addEventListener('scroll', follow, { passive: true });
    addEventListener('resize', fit);
    new ResizeObserver(fit).observe($('h2', stay));
    items.forEach((l, i) => l.addEventListener('click', () => {
      on = true;
      if (roll) { scrollTo({ top: scrollY + top() + room() * (i + .3) / 4, behavior: 'smooth' }); play(); } else turn(i);
    }));
    films.forEach((v, i) => {
      v.addEventListener('ended', () => i === at && !roll && turn((i + 1) % films.length));
      v.addEventListener('timeupdate', () => { if (v.duration && !roll) items[i].style.setProperty('--p', v.currentTime / v.duration); });
    });
    hold.addEventListener('click', () => { on = !on; play(); });
    still.addEventListener?.('change', () => { on = !still.matches; fit(); play(); });
    fit();
    new IntersectionObserver(([e]) => { near = e.isIntersecting; play(); }, { threshold: .35 }).observe($('#more-film'));
  }

  const film = $('#film'), full = $('video', film);
  $('#watch').addEventListener('click', () => { film.showModal(); sync(); full.currentTime = 0; full.play().catch(() => {}); });
  $('#close').addEventListener('click', () => film.close());
  film.addEventListener('click', e => e.target === film && film.close());
  film.addEventListener('close', () => { full.pause(); sync(); });

  // Titles and one line in the dark part come in word by word.
  const split = (el, from = 0) => { for (const n of [...el.childNodes]) { if (n.nodeType === 3) { const bits = n.textContent.split(/(\s+)/).map(t => { if (!t.trim()) return t; const w = document.createElement('span'); w.className = 'w'; w.style.setProperty('--i', from++); w.textContent = t; return w; }); n.replaceWith(...bits); } else from = split(n, from); } return from; };
  $$('main h2').forEach(h => split(h)); split($('.lit'));

  // The kite. In the first screen it flies on a string of small links from the
  // notch. When the page moves on, it takes more string and flies down the page
  // with the reader, beside the words and behind the pictures, until it lands
  // over the last title. The wind moves it, and a hand can take it and let go.
  const main = $('#main'), hero = $('.hero'), kite = $('#flyer'), path = $('#string'), ink = $('#ink'), screen = $('.screen'), hook = $('#hook'), land = $('#land');
  const links = 22, slack = 1.014, rope = Array.from({ length: links }, () => ({ x: 0, y: 0, px: 0, py: 0 }));
  const rtl = document.dir === 'rtl', knot = { x: -.48, y: .363 };   // the end of the tail, from the middle, in kite widths
  const body = { x: 0, y: 0, a: 0, va: 0, k: 1 }, ride = { n: 0, y: 0, v: 0, to: 0, pull: 0, x: 0, vx: 0 }, off = { x: 0, y: 0, vx: 0, vy: 0 };
  const lerp = (a, b, k) => a + (b - a) * k, clip = (n, a = 0, b = 1) => Math.max(a, Math.min(b, n)), ease = k => k * k * (3 - 2 * k);
  let size, notch, home, trail = [], long = false, rest = 1, little = 92, blue = [0, 0], hand = null, near = { x: 0, y: 0 }, flying = false, last = 0;
  const box = el => { let x = 0, y = 0, w = el.offsetWidth, h = el.offsetHeight; for (let e = el; e && e !== main; e = e.offsetParent) { x += e.offsetLeft; y += e.offsetTop; } return { x, y, w, h, r: x + w, b: y + h }; };
  const seek = () => { const m = main.getBoundingClientRect(), h = hook.getBoundingClientRect(); notch = { x: h.left - m.left, y: h.top - m.top }; };
  const measure = () => {
    const s = box(screen), k = kite.offsetWidth, w = main.clientWidth, phone = innerWidth <= 760, title = box($('h1')), top = s.y;
    const scale = Math.max(s.w / 896, s.h / 560), laptop = box($('.laptop'));
    // On a Mac the string is tied to the kite in the notch, and on a PC, where that is far below, to the top of the screen.
    const pc = document.documentElement.dataset.os === 'win';
    hook.style.left = `${s.x - laptop.x + s.w / 2 + (rtl ? 1 : -1) * (pc ? 0 : 94) * scale}px`; hook.style.top = `${s.y - laptop.y + (pc ? -8 : 19) * scale}px`; seek();
    size = { k, h: k * 290 / 350, w };
    home = phone ? { x: w * (rtl ? .30 : .70), y: top - 74 } : { x: Math.min(w - k * .75, Math.max(title.r + k * .55, w / 2 + s.w * .44)), y: Math.min(top - k * .5, title.b + k * .45) };
    long = innerWidth > 980 && !still.matches;
    document.documentElement.classList.toggle('flying', long);
    const [board, more, night, how, tie, halves, brains, source, faq, end] = ['.board', '.more', '.night', '.how', '.tail', '.split', '.brains', '.source', '.faq', '.end'].map(q => box($(q)));
    // The colour of the string follows what is behind it.
    ink.setAttribute('y2', main.offsetHeight);
    const at = y => `${y / main.offsetHeight * 100}%`, dark = '#101c35', stops = [[0, dark], [night.y, dark], [night.y, '#9fbcff'], [night.b, '#9fbcff'], [night.b, dark], [source.y, dark], [source.y, '#fff'], [source.b, '#fff'], [source.b, dark], [main.offsetHeight, dark]];
    ink.innerHTML = stops.map(([y, c]) => `<stop offset="${at(y)}" stop-color="${c}"/>`).join('');
    const start = { x: home.x + size.k * knot.x, y: home.y + size.k * knot.y }; start.deep = start.y; trail = [start]; if (!long) return;
    const m = (w - Math.min(1160, w - 2 * Math.max(w * .05, 18))) / 2; little = clip(m - 12, 46, 92); blue = [source.y, source.b];
    const R = w - (m + little) / 2, L = (m - little) / 2, t = land.offsetWidth / size.k, spot = box(land);
    const stop = { x: spot.x + spot.w / 2 + size.k * t * knot.x, y: spot.y + spot.h / 2 + size.k * t * knot.y };
    // Always downwards: along one side, then a long swing to the other in the gap between two parts.
    const points = [[start.x, start.y], [R, box($('.stage')).y + 330], [R, hero.offsetHeight - 340], [L, board.y + 180], [L, more.b - 60], [R, night.y + 330], [R, night.b - 230], [L, how.y + 120], [L, halves.b - 60], [R, brains.y + 90], [R, source.b - 270], [L, faq.y + 90], [L, faq.b - 150], [stop.x, stop.y]];
    trail = [];
    for (let i = 0; i < points.length - 1; i++) {
      const [ax, ay] = points[i], [bx, by] = points[i + 1], h = (by - ay) * .4, c = i ? [ax, ay + h] : [ax + (R - ax) * .55 + 20, ay - 70], n = Math.max(6, Math.round(Math.hypot(bx - ax, by - ay) / 26));
      for (let j = 0; j < n; j++) { const u = j / n, v = 1 - u; trail.push({ x: v ** 3 * ax + 3 * v * v * u * c[0] + u * u * (u + 3 * v) * bx, y: v ** 3 * ay + 3 * v * v * u * c[1] + 3 * v * u * u * (by - h) + u ** 3 * by }); }
    }
    trail.push(stop);
    let deep = -1; for (const p of trail) { deep = p.deep = Math.max(deep + .01, p.y); }
    rest = t;
  };
  // The way down is a line of points. A place on it is a number: 3.5 is half way from the third point to the fourth.
  const at = n => { const i = Math.min(Math.floor(n), trail.length - 2), u = n - i, a = trail[Math.max(i, 0)], b = trail[i + 1]; return i < 0 ? a : { x: lerp(a.x, b.x, u), y: lerp(a.y, b.y, u) }; };
  const deep = y => { if (!long) return 0; let a = 0, b = trail.length - 1; while (b - a > 1) { const m = a + b >> 1; trail[m].deep <= y ? a = m : b = m; } return a + clip((y - trail[a].deep) / (trail[b].deep - trail[a].deep)); };
  const reach = () => long ? lerp(trail[0].deep, trail.at(-1).deep, clip(scrollY / Math.max(1, document.documentElement.scrollHeight - innerHeight))) : trail[0].deep;
  // Smaller beside the words, and big again when it lands.
  const grow = () => { if (!long) return 1; const far = trail.length - 1, small = Math.min(1, little / size.k); return ride.n < far * .5 ? lerp(1, small, ease(clip(ride.n / 11))) : lerp(small, rest, ease(clip((ride.n - far + 18) / 17))); };
  // The kite turns around the end of its tail, where the string is tied.
  const hang = () => { const p = at(ride.n), c = Math.cos(body.a), s = Math.sin(body.a), k = size.k * body.k, x = knot.x * k, y = knot.y * k; body.x = ride.x + off.x - (x * c - y * s); body.y = p.y + off.y - (x * s + y * c); };
  // Near the kite the string goes where the kite goes; further up it stays on its way.
  const loose = i => ease(clip(1 - (ride.n - i) / (14 + Math.hypot(off.x + ride.x - at(ride.n).x, off.y) / 14)));
  const place = () => {
    // On a wide screen the kite and the string hang on the window, not on the page, so scrolling never shakes them.
    const lift = long ? main.getBoundingClientRect().top : 0, up = scrollY - 400, down = scrollY + innerHeight + 400, line = [];
    kite.style.transform = `translate(${body.x - size.k / 2}px,${body.y - size.h / 2 + lift}px) rotate(${body.a}rad) scale(${body.k})`;
    path.setAttribute('transform', `translate(0 ${lift})`);
    const p = at(ride.n), dx = ride.x + off.x - p.x, end = { x: p.x + dx, y: p.y + off.y };
    if (up < hero.offsetHeight) line.push(...rope);
    for (let i = line.length ? 1 : 0; i < ride.n; i++) { const p = trail[i]; if (p.y < up || p.y > down) continue; const w = loose(i); line.push({ x: p.x + dx * w, y: p.y + off.y * w }); }
    const f = n => n.toFixed(1);
    if (ride.n > 0) { const q = line.at(-1); if (line.length > 1 && Math.hypot(q.x - end.x, q.y - end.y) < 9) line.pop(); line.push(end); }
    let d = line.length ? `M${f(line[0].x)} ${f(line[0].y)}` : '';
    for (let i = 1; i < line.length - 1; i++) d += `Q${f(line[i].x)} ${f(line[i].y)} ${f((line[i].x + line[i + 1].x) / 2)} ${f((line[i].y + line[i + 1].y) / 2)}`;
    if (line.length > 1) d += `L${f(line.at(-1).x)} ${f(line.at(-1).y)}`;
    path.setAttribute('d', d);
  };
  const lay = () => {
    ride.to = reach(); ride.y = ride.to - scrollY; ride.n = deep(ride.to); ride.v = ride.vx = ride.pull = 0; off.x = off.y = off.vx = off.vy = body.a = body.va = 0; body.k = grow(); ride.x = at(ride.n).x; hang();
    const t = trail[0]; rope.forEach((p, i) => { const k = i / (links - 1); p.x = p.px = notch.x + (t.x - notch.x) * k; p.y = p.py = notch.y + (t.y - notch.y) * k + Math.sin(k * Math.PI) * 46; });
    place();
  };
  const step = (t, dt) => {
    if (long) {   // the reader pulls the kite along the string, and it catches up softly
      // Its height is kept on the window, so the start and the end of a scroll are never felt as a jump.
      const w = 6, goal = clip(ride.to - scrollY - clip(ride.pull * .045, -70, 70), innerHeight * .1, innerHeight * .8); ride.v += ((goal - ride.y) * w * w - 2 * w * ride.v) * dt; ride.y += ride.v * dt;
      ride.n = deep(clip(ride.y + scrollY, trail[0].deep, trail.at(-1).deep));
    }
    body.k = grow();
    const p = at(ride.n), calm = lerp(1, .55, clip(ride.n / 8)), speed = ride.vx;
    ride.vx += ((p.x - ride.x) * 121 - 22 * ride.vx) * dt; ride.x += ride.vx * dt;   // across, it swings after the string
    let goal = { x: (Math.sin(t * .9) * 12 + Math.sin(t * 2.1) * 4) * calm + near.x, y: Math.sin(t * 1.3 + 1) * 10 * calm + near.y };
    if (hand) goal = { x: hand.x - body.x + off.x, y: hand.y - body.y + off.y };
    const w = hand ? 26 : 4.2, z = hand ? 1 : .55;
    off.vx += ((goal.x - off.x) * w * w - 2 * z * w * off.vx) * dt; off.vy += ((goal.y - off.y) * w * w - 2 * z * w * off.vy) * dt; off.x += off.vx * dt; off.y += off.vy * dt;
    const lean = clip((speed + off.vx) * .00042 + off.vy * .0003, -.24, .24) + Math.sin(t * 1.7) * .035; body.va += ((lean - body.a) * 40 - 9 * body.va) * dt; body.a += body.va * dt;
    hang();
    if (scrollY > hero.offsetHeight) return;
    const n = loose(0), end = { x: trail[0].x + (off.x + ride.x - p.x) * n, y: trail[0].y + off.y * n }, dist = Math.hypot(end.x - notch.x, end.y - notch.y), link = dist * slack / (links - 1);
    for (const [i, p] of rope.entries()) { const vx = (p.x - p.px) * .94, vy = (p.y - p.py) * .94; p.px = p.x; p.py = p.y; p.x += vx + Math.sin(t * 1.6 + i * .5) * 5 * dt * dt; p.y += vy + 240 * dt * dt; }
    for (let n = 0; n < 14; n++) {
      Object.assign(rope[0], notch); Object.assign(rope[links - 1], end);
      for (let i = 1; i < links; i++) { const a = rope[i - 1], b = rope[i], dx = b.x - a.x, dy = b.y - a.y, d = Math.hypot(dx, dy) || 1, f = Math.max(0, d - link) / d / 2; a.x += dx * f; a.y += dy * f; b.x -= dx * f; b.y -= dy * f; }
    }
    Object.assign(rope[0], notch); Object.assign(rope[links - 1], end);
  };
  const frame = ms => {
    if (!flying) return;
    const dt = clip((ms - last) / 1000, .001, .034), to = reach(); last = ms;
    if (scrollY < hero.offsetHeight) seek();
    if (Math.abs(to - ride.to) > innerHeight) { hand = null; lay(); }   // a link was clicked, or the page opened half way down
    ride.pull = lerp(ride.pull, (to - ride.to) / dt, .12); ride.to = to;
    step(ms / 1000, dt / 2); step(ms / 1000, dt / 2); place();
    main.classList.toggle('away', ride.n > 9); kite.classList.toggle('light', body.y > blue[0] && body.y < blue[1]);
    const v = parts[now]; if (v.duration) tabs[now].style.setProperty('--p', v.currentTime / v.duration);
    requestAnimationFrame(frame);
  };
  const fly = () => { const on = !still.matches && (long || heroSeen); if (on && !flying) { flying = true; last = performance.now(); requestAnimationFrame(frame); } else if (!on) flying = false; };
  let heroSeen = true;
  measure(); lay(); fly();
  new ResizeObserver(() => { const w = size.w; measure(); if (!flying || Math.abs(w - size.w) > 40) lay(); fly(); }).observe(main);
  document.fonts?.ready.then(() => { measure(); fly(); });
  new IntersectionObserver(([e]) => { heroSeen = e.isIntersecting; fly(); }).observe(hero);
  still.addEventListener('change', () => { wanted = !still.matches; measure(); lay(); fly(); sync(); });
  hero.addEventListener('pointermove', e => { if (e.pointerType !== 'mouse' || hand) return; const h = main.getBoundingClientRect(), dx = e.clientX - h.left - home.x, dy = e.clientY - h.top - home.y, k = 26 / (1 + Math.hypot(dx, dy) / 260); near = { x: dx / 40 * k / 10, y: dy / 40 * k / 10 }; });
  kite.addEventListener('pointerdown', e => {
    if (still.matches) return;
    kite.setPointerCapture(e.pointerId);
    const h = main.getBoundingClientRect(), off = { x: e.clientX - h.left - body.x, y: e.clientY - h.top - body.y };
    const move = e => { const h = main.getBoundingClientRect(); hand = { x: e.clientX - h.left - off.x, y: e.clientY - h.top - off.y }; };
    const drop = () => { hand = null; kite.removeEventListener('pointermove', move); };
    move(e); kite.addEventListener('pointermove', move);
    for (const n of ['pointerup', 'pointercancel']) kite.addEventListener(n, drop, { once: true });
  });

  // The numbers count up the first time they are seen.
  // (The Mac's and the one of Windows stand side by side, and one is hidden.)
  if (!still.matches) $$('.source dd').flatMap(dd => dd.children.length ? [...dd.children] : [dd]).forEach(dd => {
    const text = dd.textContent, m = text.match(/^([\d,]+)(\+?)$/), full = m && +m[1].replace(/,/g, ''); if (!full) return;
    const eye = new IntersectionObserver(([e]) => { if (!e.isIntersecting) return; eye.disconnect(); const t0 = performance.now(), go = t => { const k = clip((t - t0) / 1300), n = Math.round(full * (1 - (1 - k) ** 4)); dd.textContent = k < 1 ? n.toLocaleString('en-US') : text; if (k < 1) requestAnimationFrame(go); }; requestAnimationFrame(go); }, { threshold: .6 }); eye.observe(dd);
  });

  // The cards: they stay under the finger, and slide on when thrown.
  const table = $('#table'); let top = 1;
  for (const card of $$('.card')) {
    let x = 0, y = 0, vx = 0, vy = 0, trail = [], held = false, run = 0;
    const put = () => { card.style.transform = `translate(${x}px,${y}px)`; };
    const room = () => { const t = table.getBoundingClientRect(), c = card.getBoundingClientRect(), g = 12; return [x + t.left - c.left + g, x + t.right - c.right - g, y + t.top - c.top + g, y + t.bottom - c.bottom - g]; };
    const glide = (tx, ty) => {
      const id = ++run; let before = performance.now();
      const go = t => {
        if (id !== run) return;
        const dt = Math.min(.032, (t - before) / 1000); before = t;
        for (let i = 0; i < 4; i++) { const h = dt / 4, w = 9, z = .85; vx += ((tx - x) * w * w - 2 * z * w * vx) * h; vy += ((ty - y) * w * w - 2 * z * w * vy) * h; x += vx * h; y += vy * h; }
        put();
        if (Math.abs(vx) + Math.abs(vy) + Math.abs(tx - x) + Math.abs(ty - y) > .4) requestAnimationFrame(go); else { x = tx; y = ty; put(); }
      };
      requestAnimationFrame(go);
    };
    card.addEventListener('pointerdown', e => {
      if (e.pointerType !== 'mouse' && innerWidth <= 760) return;   // on a phone the page scrolls
      card.setPointerCapture(e.pointerId); held = true; run++; card.style.zIndex = ++top;
      const sx = e.clientX - x, sy = e.clientY - y; trail = [[e.timeStamp, e.clientX, e.clientY]];
      const move = e => { x = e.clientX - sx; y = e.clientY - sy; trail.push([e.timeStamp, e.clientX, e.clientY]); if (trail.length > 6) trail.shift(); put(); };
      const up = e => {
        held = false; card.removeEventListener('pointermove', move);
        const [t, a, b] = trail[0], s = Math.max(.016, (e.timeStamp - t) / 1000), idle = e.timeStamp - trail.at(-1)[0] > 80;
        vx = idle ? 0 : (e.clientX - a) / s; vy = idle ? 0 : (e.clientY - b) / s;
        if (still.matches) vx = vy = 0;
        const [l, r, u, d] = room(), clamp = (n, a, b) => Math.max(Math.min(a, b), Math.min(Math.max(a, b), n));
        glide(clamp(x + vx * .16, l, r), clamp(y + vy * .16, u, d));
      };
      card.addEventListener('pointermove', move);
      for (const n of ['pointerup', 'pointercancel']) card.addEventListener(n, e => held && up(e), { once: true });
    });
    addEventListener('resize', () => { run++; x = y = vx = vy = 0; put(); });
  }

  // The question in the notch. After an answer, it asks again.
  const ask = $('#ask'), bubble = $('.bubble', ask); let again;
  const say = state => { ask.dataset.state = state; bubble.classList.remove('in'); void bubble.offsetWidth; bubble.classList.add('in'); };
  $$('button', ask).forEach(b => b.addEventListener('click', () => { say(b.dataset.to); clearTimeout(again); again = setTimeout(() => say('ask'), 3600); }));

  // Kitte cannot be installed on a phone. There the button passes the page on to the computer.
  $$('.send').forEach(b => { const word = b.textContent; b.addEventListener('click', async () => {
    const url = new URL(location.pathname, location.origin); if (document.documentElement.dataset.os === 'win') url.searchParams.set('for', 'windows');
    try { if (navigator.share) return await navigator.share({ title: document.title, url: url.href }); } catch (e) { if (e.name === 'AbortError') return; }
    try { await navigator.clipboard.writeText(url.href); b.textContent = b.dataset.done; setTimeout(() => { b.textContent = word; }, 2400); } catch {}
  }); });

  const copy = $('#copy'), word = copy.textContent;
  copy.addEventListener('click', async () => {
    try { await navigator.clipboard.writeText($('#clone').textContent); copy.textContent = copy.dataset.done; setTimeout(() => { copy.textContent = word; }, 1800); }
    catch { getSelection().selectAllChildren($('#clone')); }
  });
}
