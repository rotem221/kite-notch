// What every page of the site shares: the menu that shrinks as you scroll, the
// way back to the top, and the accessibility settings. It is loaded in the head,
// so saved settings are in place before anything is drawn.
{
  const html = document.documentElement, $ = s => document.querySelector(s), key = 'kitte-accessibility';
  const calm = matchMedia('(prefers-reduced-motion: reduce)'), listeners = new Set();
  const plain = { size: 0, contrast: false, gray: false, links: false, font: false, space: false, motion: false, cursor: false, guide: false };
  let set = { ...plain };
  try { const saved = JSON.parse(localStorage.getItem(key)); for (const k in plain) if (typeof saved?.[k] === typeof plain[k]) set[k] = saved[k]; } catch {}

  // Motion is off when the Mac asks for it, or when it was turned off here.
  window.still = { get matches() { return calm.matches || set.motion; }, addEventListener: (_, f) => listeners.add(f) };
  calm.addEventListener('change', () => listeners.forEach(f => f()));

  const apply = () => {
    html.style.setProperty('--z', [1, 1.18, 1.36][set.size] ?? 1);
    for (const k in plain) if (k !== 'size') html.classList.toggle(`a-${k}`, set[k]);
    $('#motion').media = set.motion ? 'not all' : 'all';
  };
  html.classList.add('js'); apply();
  // The logo waits to be written (logo.js), and never for long.
  if (html.hasAttribute('data-front') && !window.still.matches) { html.classList.add('logo-wait'); setTimeout(() => html.classList.remove('logo-wait'), 1500); }

  // The page speaks of a Mac or of a PC with Windows: the visitor's own, unless
  // the link says otherwise (?for=windows) or the switch was used before.
  const saved = (() => { try { return localStorage.getItem('kitte-computer'); } catch {} })(), asked = new URLSearchParams(location.search).get('for');
  const own = /windows/i.test(navigator.userAgentData?.platform || navigator.userAgent) ? 'win' : 'mac';
  html.dataset.os = asked ? (/^win/i.test(asked) ? 'win' : 'mac') : ['mac', 'win'].includes(saved) ? saved : own;

  // A phone or a tablet (an iPad says that it is a Mac, and has a touch screen).
  html.classList.toggle('phone', /android|iphone|ipad|ipod|mobile/i.test(navigator.userAgent) || /mac/i.test(navigator.platform) && navigator.maxTouchPoints > 1);

  addEventListener('DOMContentLoaded', () => {
    // The menu becomes a small glass block, and goes back to its full size at the top.
    // While the answers fill the screen it steps aside; scrolling up brings it back.
    const pin = $('.pin'), table = $('#table'), up = $('#up'), ring = $('#up circle'); let last = scrollY, down = false, asked = false;
    const look = () => {
      asked = false; const y = scrollY, far = html.scrollHeight - innerHeight;
      if (Math.abs(y - last) > 3) { down = y > last; last = y; }
      html.classList.toggle('small', y > (html.classList.contains('small') ? 40 : 90));
      const r = pin?.getBoundingClientRect(), full = r && r.top < 60 && r.bottom > innerHeight * .8 && getComputedStyle(table).position === 'sticky';
      html.classList.toggle('aside', Boolean(full && down));
      // On a small screen the round buttons cover words: they step aside too, until the reader goes back up.
      html.classList.toggle('reading', down && y > 90 && y < far - 40);
      up.classList.toggle('on', y > 700); up.tabIndex = y > 700 ? 0 : -1; ring.style.strokeDashoffset = 1 - Math.min(1, y / Math.max(1, far));
    };
    addEventListener('scroll', () => { if (!asked) { asked = true; requestAnimationFrame(look); } }, { passive: true }); addEventListener('resize', look); look();
    up.addEventListener('click', () => { scrollTo({ top: 0, behavior: window.still.matches ? 'instant' : 'smooth' }); $('.brand').focus({ preventScroll: true }); });

    const panel = $('#ease'), open = $('#ease-open'), guide = $('#guide'), sizes = [...panel.querySelectorAll('[data-size]')], switches = [...panel.querySelectorAll('[data-set]')];
    const show = () => {
      sizes.forEach((b, i) => b.setAttribute('aria-pressed', i === set.size)); switches.forEach(b => b.setAttribute('aria-checked', set[b.dataset.set]));
      open.classList.toggle('on', Object.keys(plain).some(k => set[k] !== plain[k]));
    };
    const change = more => { const was = window.still.matches; set = { ...set, ...more }; apply(); show(); try { localStorage.setItem(key, JSON.stringify(set)); } catch {} if (was !== window.still.matches) listeners.forEach(f => f()); dispatchEvent(new Event('resize')); };
    sizes.forEach((b, i) => b.addEventListener('click', () => change({ size: i })));
    switches.forEach(b => b.addEventListener('click', () => change({ [b.dataset.set]: !set[b.dataset.set] })));
    $('#ease-reset').addEventListener('click', () => change(plain));
    document.querySelectorAll('[data-ease]').forEach(b => b.addEventListener('click', () => panel.showModal()));
    $('#ease-close').addEventListener('click', () => panel.close());
    panel.addEventListener('click', e => e.target === panel && panel.close());
    addEventListener('pointermove', e => { if (set.guide) guide.style.transform = `translateY(${e.clientY - 26}px)`; }, { passive: true });
    show();
  });
}
