// The eight short films of the web page on Windows: every picture is a pure
// function of the time. `film.html?scene=ask&lang=en`, and then at(2.5).
// The desktop's own icons, wallpaper and fonts are taken from the Windows that
// draws it (icons.ps1) and are not part of this repository.
const Q = new URLSearchParams(location.search), scene = Q.get('scene') || 'ask', he = Q.get('lang') === 'he';
const say = (h, e) => he ? h : e, art = Q.get('art') || 'art';
const small = ['follow', 'text', 'tell', 'teach'].includes(scene), W = small ? 840 : 1120, H = small ? 525 : 700;
const stage = document.getElementById('stage'), layer = n => document.getElementById(n);
Object.assign(document.documentElement, { lang: he ? 'he' : 'en', dir: he ? 'rtl' : 'ltr' });
stage.style.cssText = `width:${W}px;height:${H}px`;

const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
const ease = (t, a, b) => { const x = clamp((t - a) / (b - a)); return x * x * x * (x * (6 * x - 15) + 10); };
const spring = (t, a, r = .32) => { if (t <= a) return 0; const w = 2 * Math.PI / r * (t - a); return 1 - (1 + w) * Math.exp(-w); };
const arc = (a, b, k, bend = .1) => { const dx = b.x - a.x, dy = b.y - a.y, h = Math.sin(k * Math.PI) * bend; return { x: a.x + dx * k - dy * h, y: a.y + dy * k + dx * h }; };
/** Through several places: [[from, to, place], …], and resting between them. */
const way = (t, start, steps) => { let p = start; for (const [a, b, q] of steps) { if (t < a) break; p = arc(p, q, ease(t, a, b)); } return p; };
/** The middle of a thing in a window (or another part of it), whatever moves around it. */
const at = (id, fx = .5, fy = .5) => { let e = document.getElementById(id), x = 0, y = 0; if (!e) return { x: W / 2, y: H / 2 }; const w = e.offsetWidth || 0, h = e.offsetHeight || 0; for (; e && e !== stage; e = e.offsetParent) { x += e.offsetLeft; y += e.offsetTop; } return { x: x + w * (he ? 1 - fx : fx), y: y + h * fy }; };
const put = (n, html) => { const e = layer(n); if (e.was !== html) { e.innerHTML = html; e.was = html; } };
const g = (code, more = '') => `<i class="g" ${more}>&#x${code};</i>`;
const icon = n => n === 'reports' ? 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect x="3" y="3" width="26" height="26" rx="5" fill="#0f7b6c"/><path d="M9 24v-7h3.500v7zM14.300 24V9h3.500v15zM19.600 24V13h3.500v11z" fill="#fff"/></svg>') : `${art}/${n}.png`;

// The desktop

const start = '<svg width="25" height="25" viewBox="0 0 25 25"><defs><linearGradient id="st" x1="0" y1="0" x2="1" y2="1"><stop stop-color="#6fd6fb"/><stop offset="1" stop-color="#0a6fd6"/></linearGradient></defs><path fill="url(#st)" d="M1 2a1 1 0 0 1 1-1h10v11H1zM13 1h10a1 1 0 0 1 1 1v10H13zM1 13h11v11H2a1 1 0 0 1-1-1zM13 13h11v10a1 1 0 0 1-1 1H13z"/></svg>';
const kite = '<path d="M86 214 134 74Q140 61 158 54L318 2Q338-5 337 10 336 15 328 22 204 106 86 214Z"/><path d="M89 218Q213 144 335 18L284 160Q279 177 263 184Z"/><path d="M0 264C22 278 63 274 86 224 65 247 38 263 0 264Z"/>';
const desk = apps => `<img class="paper" src="${art}/wallpaper.jpg"><div class="bin"><img src="${icon('bin')}">${say('סל המיחזור', 'Recycle Bin')}</div>
<div class="bar"><span class="b">${start}</span>${small ? '' : `<span class="find">${g('E721')}${say('חיפוש', 'Search')}</span>`}${['explorer', 'edge', ...(small ? [] : ['store']), ...Object.keys(apps).filter(a => !['explorer', 'edge', 'store'].includes(a))].map(a => `<span class="b ${apps[a] || ''}"><img src="${icon(a)}"></span>`).join('')}
<span class="tray">${g('E70E', 'class="g up"').replace('class="g" ', '')}<span>${say('עבר', 'ENG')}</span>${g('E701')}${g('E767')}${g('E83F')}<span dir="ltr">${say('9:41', '9:41 AM')}<br>${say('15/09/2026', '9/15/2026')}</span>${g('EA8F')}</span></div>`;
const win = (id, title, pic, [x, y, w, h], body, { k = 1, tab, kind = '' } = {}) => `<div class="win ${kind}" id="${id}" style="inset-inline-start:${x}px;top:${y}px;width:${w}px;height:${h}px;opacity:${clamp(k * 1.4)};transform:scale(${.93 + .07 * k})"><div class="title">${tab ? `${kind === 'edge' ? `<span class="tabs">${g('E70D')}</span>` : ''}<span class="tab"><img src="${icon(pic)}">${title}${g('E8BB')}</span>${g('E710', 'style="font-size:11px;margin:0 6px"')}` : `<img src="${icon(pic)}">${title}`}<span class="sp"></span>${['E921', 'E922', 'E8BB'].map(c => `<span class="c">${g(c)}</span>`).join('')}</div>${body}</div>`;
const notepad = (id, name, rect, text, count, more) => win(id, name, 'notepad', rect, `<div class="menu"><span>${say('קובץ', 'File')}</span><span>${say('עריכה', 'Edit')}</span><span>${say('תצוגה', 'View')}</span><i style="flex:1"></i>${g('E713')}</div><div class="page">${text}</div><div class="foot"><span>${say(`שורה 1, עמודה ${more ? count + 1 : 1}`, `Ln 1, Col ${more ? count + 1 : 1}`)}</span><span>${count} ${say('תווים', 'characters')}</span><span>100%</span><span>UTF-8</span></div>`, { tab: true, ...more });

// Kitte

const bars = (t, on = 1, tall = 14, n = 4) => `<span class="lines">${[...Array(n)].map((_, i) => `<i style="height:${(3 + on * (tall - 3) * Math.abs(Math.sin(t * 5.6 + i * 1.2))).toFixed(1)}px"></i>`).join('')}</span>`;
const ruler = document.createElement('canvas').getContext('2d');
const wide = (text, font = '500 14px Rubik') => { ruler.font = font; return ruler.measureText(text).width; };
/** Where Kitte lives: in the taskbar, beside the clock. It is always there, small at rest. */
const home = () => 18 + document.querySelector('.tray').offsetWidth;
/** `states`: [time, word, sign, mode], and [time] when it rests again. */
const capsule = (t, states) => {
  let i = -1; while (i + 1 < states.length && states[i + 1][0] <= t) i++;
  if (i < 0) { i = 0; states = [[-9]]; }
  const size = s => Math.ceil(wide(s[1])) + (s[2] ? 25 : 0) + 108, gone = !states[i][1], s = gone ? states[i - 1] || ['', '', '', ''] : states[i], from = states[i][0];
  const first = i === 0 || !states[i - 1][1], rest = gone && t > from + .34, k = spring(t, from, first ? .42 : .3), out = gone ? ease(t, from, from + .34) : 0;
  const w = gone ? size(s) + (80 - size(s)) * out : first ? 80 + (size(s) - 80) * k : size(states[i - 1]) + (size(s) - size(states[i - 1])) * k;
  capsule.wide = w;
  const [, word, sign, mode] = s, busy = mode === 'work' && out < .5, breath = mode && !gone ? (busy ? .72 + .28 * Math.sin(t * 3.2) : .5 + .5 * Math.abs(Math.sin(t * 4.1))) : 0;
  const mark = sign === 'dots' ? `<span class="dots">${[0, 1, 2].map(j => `<i style="opacity:${.35 + .65 * Math.abs(Math.sin(t * 3 + j * .7))}"></i>`).join('')}</span>` : sign === 'voice' ? bars(t, .8, 11).replaceAll('#6e93ff', '#5b95ff') : sign === 'eye' ? '<svg width="16" height="12" viewBox="0 0 16 12" fill="none" stroke="#5b95ff" stroke-width="1.5"><path d="M1 6q7-9 14 0-7 9-14 0z"/><circle cx="8" cy="6" r="2" fill="#5b95ff"/></svg>' : '';
  return `<div class="cap" id="cap" style="inset-inline-end:${home()}px;width:${w}px;top:${H - 42}px;box-shadow:inset 0 0 0 1.5px rgb(143 184 255/${.85 * breath}),inset 0 0 ${8 + 5 * breath}px rgb(58 107 255/${.8 * breath})"><span class="in" style="opacity:${rest ? 0 : gone ? 1 - out : first ? ease(t, from + .06, from + .26) : word.slice(0, 7) === states[i - 1][1].slice(0, 7) ? 1 : ease(t, from, from + .16)}">${mark}${word}</span><span class="side">${busy ? '<i class="stop"></i>' : `<svg class="k" viewBox="-6 -8 350 290" fill="#8fb0ff" style="filter:drop-shadow(0 0 4px #3a6bff)">${kite}</svg>`}</span><span class="side">${bars(t + 1, .9)}</span></div>`;
};
/** What the person says: each word as it is heard. */
const said = (t, text, a, b, gone, y = 122) => {
  const k = spring(t, a - .25) * (1 - ease(t, gone, gone + .3)); if (k < .001) return '';
  const words = text.split(' '), step = (b - a) / words.length;
  return `<div class="said" style="left:50%;top:${H - y + 14 * (1 - k)}px;transform:translateX(-50%) scale(${.94 + .06 * k});opacity:${k}">${bars(t, t < b + .1 ? 1 : .1, 18)}<span>${words.map((w, i) => `<span style="opacity:${ease(t, a + step * i, a + step * i + .22)}">${w}</span>`).join(' ')}</span></div>`;
};
const card = (t, html, size, y, a, gone = 99, x = 50) => { const k = spring(t, a, .4) * (1 - ease(t, gone, gone + .25)); return k < .001 ? '' : `<div class="card" style="font-size:${size}px;left:${x}%;top:${y - 12 * (1 - k)}px;transform:translateX(-50%) scale(${.86 + .14 * k});transform-origin:50% 0;opacity:${clamp(k * 1.3)}">${html}</div>`; };
const ring = (t, p, a, color) => { const k = (t - a) / .5; if (k <= 0 || k >= 1) return ''; const d = 10 + 46 * k; return `<i class="ring" style="left:${p.x - d / 2}px;top:${p.y - d / 2}px;width:${d}px;height:${d}px;color:${color};opacity:${1 - k}"></i>`; };
const kitePointer = (t, p, see, clicks = []) => see < .01 ? '' : clicks.map(c => ring(t, p, c, '#6589ff')).join('') + `<svg class="ptr" style="left:${p.x}px;top:${p.y}px;opacity:${see};filter:drop-shadow(0 3px 4px rgb(16 28 53/.4))" width="24" height="24" viewBox="0 0 18 18"><path d="M.6.3 16.4 6.7Q17.3 7.1 16.5 7.5L10.5 9.1Q9.4 9.4 9.1 10.5L7.5 16.5Q7.1 17.3 6.7 16.4L.3.6Q0 0 .6.3Z" fill="#101c35" stroke="#fff" stroke-width="3.6" stroke-linejoin="round" paint-order="stroke"/></svg>`;
const mouse = (t, p, see, click = -9) => see < .01 ? '' : `<svg class="ptr" style="left:${p.x}px;top:${p.y}px;opacity:${see};transform-origin:0 0;transform:scale(${t > click && t < click + .14 ? .85 : 1});filter:drop-shadow(1px 2px 2px rgb(0 0 0/.3))" width="17" height="25" viewBox="0 0 12 19"><path d="M.5.8v16.1l3.8-3.6 2.3 5.3 2.7-1.2-2.3-5.1h5z" fill="#fff" stroke="#000" stroke-width="1" stroke-linejoin="round"/></svg>`;
const kitePlace = { x: he ? 340 : W - 340, y: H - 96 };

// The scenes: [seconds, the moment of the still picture, a function of the time]

const quote = he ? w => `״${w}״` : w => `“${w}”`;
const mails = [[say('דנה', 'Dana'), say('המדפסת בקומה 2 לא עובדת', 'Floor 2 printer is down'), '#b4509a'], [say('אבי', 'Avi'), say('בקשה לעכבר חדש', 'Request for a new mouse'), '#2f7d6b'], [say('רונית', 'Ronit'), say('אין לי גישה לתיקייה', 'I can’t open a folder'), '#8a5cc7'], [say('נועם', 'Noam'), say('עדכון תוכנה למחשב', 'Software update needed'), '#c2621f']];
const tasks = [say('לתקן את המדפסת', 'Fix the printer'), say('להזמין עכבר', 'Order a mouse'), say('לתת גישה לתיקייה', 'Give folder access'), say('לעדכן תוכנה', 'Update the software')];
const face = (n, c) => `<span class="face" style="background:${c}">${n[0]}</span>`;
let shapes, whole; // of the cat

const scenes = {
  ask: [8, 6.7, t => {
    put('desk', desk({}));
    const down = t > 1.05 && t < 1.35, k = spring(t, .35) * (1 - ease(t, 1.6, 1.85));
    put('over', (k > .001 ? `<div class="keys" dir="ltr" style="left:50%;top:${H - 140 + 14 * (1 - k)}px;transform:translateX(-50%);opacity:${k}">${['Ctrl', 'Alt', 'L'].map((w, i) => { const p = t > .85 + i * .08 && t < 1.4; return `<kbd style="${p ? 'transform:translateY(3px);box-shadow:0 1px 0 #b9c6de,0 6px 16px rgb(16 28 53/.3)' : ''}">${w}</kbd>`; }).join('')}</div>` : '')
      + capsule(t, [[1.2, say('מה עושים היום?', 'What can I do for you?'), '', 'voice'], [2.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [4.45, say('עובד', 'Working'), 'dots', 'work'], [5.5]])
      + said(t, say('קייט, תחלק 1,240 שקל בין חמישה חברים', 'Kitte, split 1,240 dollars between five friends'), 2.1, 4, 4.9)
      + card(t, say('<h3>248 ₪ לכל אחד</h3><li>1,240 חלקי 5</li>', '<h3>$248 each</h3><li>1,240 divided by 5</li>'), 27, 214, 5.35));
  }],
  work: [12, 6.6, t => {
    const a = 2.7, step = 1.55, n = 4, end = a + step * n + .25, i = clamp(Math.floor((t - a) / step), 0, n - 1), k = (t - a) / step - i, done = mails.filter((_, j) => t > a + step * (j + .78)).length, out = ease(t, end, end + .4);
    put('desk', desk({ outlook: 'on', todo: 'bg' }));
    put('win', win('mail', say('דואר', 'Mail'), 'outlook', [164, 78, 396, 408], `<div class="mail"><div class="rail">${g('E715')}${g('E787')}${g('E716')}${g('E73E')}</div><div class="list"><div class="h">${say('דואר נכנס', 'Inbox')}<small class="on">${say('ממוקד', 'Focused')}</small><small>${say('אחר', 'Other')}</small>${g('E71C')}</div>${mails.map(([who, what, c], j) => { const read = t > a + step * (j + .36); return `<div class="row ${read ? '' : 'new'} ${read && j >= done ? 'at' : ''}" id="m${j}" style="opacity:${j < done ? .5 : 1}">${face(who, c)}<span><b>${who}</b><em>${what}</em></span><time>${9 - (j > 1)}:${['32', '10', '55', '28'][j]}</time></div>`; }).join('')}</div></div>`)
      + win('todo', 'To Do', 'todo', [576, 78, 380, 408], `<div class="todo"><h4>${g('E80F')}${say('משימות', 'Tasks')}</h4><p class="add">${g('E710')}${say('הוספת משימה', 'Add a task')}</p>${tasks.map((w, j) => { const s = spring(t, a + step * (j + .78)); return `<p id="t${j}" style="opacity:${s};transform:scale(${.94 + .06 * s})"><i class="o"></i>${w}${g('E734', 'style="margin-inline-start:auto;color:#6b7280"')}</p>`; }).join('')}</div>`));
    const m = j => at('m' + j, .7), d = j => at('t' + j, .62), from = i ? d(i - 1) : kitePlace;
    const p = t < a ? kitePlace : k < .46 ? arc(from, m(i), ease(k, 0, .34)) : arc(m(i), d(i), ease(k, .46, .74));
    put('over', capsule(t, [[.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [2.2, say('עובד', 'Working'), 'dots', 'work'], ...tasks.map((_, j) => [j ? a + step * (j - .22) : 2.7, say(`מוסיף משימות · ${j + 1}/4`, `Adding tasks · ${j + 1}/4`), '', 'work']), [end + .1]])
      + kitePointer(t, p, ease(t, 2.3, 2.5) * (1 - out), mails.flatMap((_, j) => [a + step * (j + .36), a + step * (j + .76)]))
      + card(t, say('<h3>סיימתי</h3><li>4 מיילים נקראו</li><li>4 משימות נוספו</li>', '<h3>Done</h3><li>4 emails read</li><li>4 tasks added</li>'), 26, 210, end + .15)
      + said(t, say('קייט, תהפוך את המיילים האלה למשימות', 'Kitte, turn these emails into tasks'), .5, 1.9, 2.5));
  }],
  approve: [9.5, 6.1, t => {
    const asked = 4.7, ok = 7, sent = t > ok + .55, text = say('היי דנה, אני מאחר בעשר דקות. אפשר להתחיל בלעדיי?', 'Hi Dana, I’m ten minutes late. Can you start without me?'), typed = text.slice(0, Math.round(ease(t, 2.4, 4) * text.length));
    put('desk', desk({ outlook: 'on' }));
    put('win', win('new', say('הודעה חדשה', 'New message'), 'outlook', [250, 84, 620, 322], `<div class="write"><div class="do"><span class="send ${sent ? 'ok' : ''}" id="send">${sent ? g('E73E') : g('E724')}${sent ? say('נשלח', 'Sent') : say('שליחה', 'Send')}</span>${g('E723')}${g('E8B9')}${g('E76E')}${g('E74D')}</div><div class="to"><u>${say('אל', 'To')}</u><span class="chip">${face(mails[0][0], mails[0][2])}${mails[0][0]}</span></div><div class="to">${say('מאחר קצת', 'Running late')}</div><div class="words">${typed}${t > 2.2 && t < asked ? '<i class="caret"></i>' : ''}</div></div>`));
    const k = spring(t, asked, .38) * (1 - ease(t, ok + .15, ok + .35)), press = t > ok && t < ok + .14;
    let over = capsule(t, [[.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [2.05, say('כותב לדנה', 'Writing to Dana'), 'dots', 'work'], [asked, say('מחכה לך', 'Waiting for you'), '', 'work'], [ok + .3, say('שולח', 'Sending'), 'dots', 'work'], [ok + 1, say('ההודעה לדנה נשלחה', 'Sent to Dana'), '', '']])
      + (k > .001 ? `<div class="ask" id="ask" style="inset-inline-end:${home() + capsule.wide / 2 - 165}px;bottom:${48 + 13}px;opacity:${clamp(k * 1.4)};transform:scale(${.6 + .4 * k});transform-origin:50% 100%"><b><svg viewBox="0 0 16 15"><path d="M8 1 15 14H1z" fill="none" stroke="#ff9500" stroke-width="1.7" stroke-linejoin="round"/><path d="M8 5.5v4M8 11.4v.6" stroke="#ff9500" stroke-width="1.7" stroke-linecap="round"/></svg>${say('לשלוח את ההודעה לדנה?', 'Send the message to Dana?')}</b><p>${say('ב-Outlook', 'in Outlook')}</p><div><u class="y" id="yes" style="${press ? 'transform:scale(.92)' : ''}">${say('אשר', 'Approve')}</u><u>${say('דחה', 'Deny')}</u><small>${say('או אמור ״כן״ / ״לא״', 'or say “yes” / “no”')}</small></div></div>` : '')
      + said(t, say('קייט, תכתוב לדנה שאני מאחר', 'Kitte, tell Dana I’m running late'), .5, 1.7, 2.2);
    put('over', over);
    const send = at('send', .84, .72), yes = document.getElementById('yes') ? (scenes.yes = at('yes', .78, .66)) : scenes.yes || kitePlace, side = he ? W - 150 : 150;
    put('hand', kitePointer(t, way(t, { x: W / 2, y: 330 }, [[4, 4.6, send]]), ease(t, 2.2, 2.4) * (1 - ease(t, 8, 8.3)), [ok + .45]) + mouse(t, way(t, { x: side, y: 470 }, [[5.7, 6.75, yes]]), ease(t, 5.5, 5.8) * (1 - ease(t, 7.6, 7.9)), ok));
  }],
  draw: [13, 12.4, t => {
    put('desk', desk({}));
    const a = 3.4, b = 12, k = spring(t, a, .45), now = clamp((t - a) / (b - a)) * whole, over = t > b;
    let pen = null, svg = '';
    for (const s of shapes) {
      const p = clamp((now - s.from) / s.cost); if (p <= 0) break;
      if (p < 1) pen = s.el.getPointAtLength(s.long * p);
      const own = s.stroke && s.stroke !== 'none', line = own ? s.stroke : s.fill, thick = own ? s.width : 3;
      svg += p >= 1 ? s.html : `<g fill-opacity="${s.fill === 'none' ? 0 : ease(p, .55, 1)}">${s.html.replace(/\/?>$/, '')} style="stroke:${line};stroke-width:${thick};stroke-dasharray:${s.long * p} ${s.long + 9}"/></g>`;
    }
    const w = 350, h = 420, x = (W - w) / 2, y = 86;
    put('over', (k > .001 ? `<div class="leaf" dir="ltr" style="left:${x}px;top:${y}px;width:${w}px;height:${h}px;opacity:${clamp(k * 1.3)};transform:scale(${.9 + .1 * k})"><svg width="${w}" height="${h}" viewBox="0 0 400 480">${scenes.defs}${svg}</svg></div>` : '')
      + capsule(t, [[.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [2.2, say('מצייר', 'Drawing'), 'dots', 'work'], [b + .1, say('הציור מוכן', 'The drawing is ready'), '', '']])
      + (pen ? `<svg class="ptr" style="left:${x + pen.x * w / 400}px;top:${y + pen.y * h / 480}px;filter:drop-shadow(0 2px 3px rgb(16 28 53/.4))" width="1" height="1"><g transform="rotate(38)"><path d="M0 0 5-12V-44Q0-48-5-44V-12Z" fill="#3a7bff" stroke="#fff" stroke-width="1.6"/><path d="M0 0 5-12H-5Z" fill="#ffe2b8"/><path d="M0 0 2-5H-2Z" fill="#101c35"/></g></svg>` : '')
      + said(t, say('קייט, תצייר לי חתול', 'Kitte, draw me a cat'), .5, 1.6, 2.3));
  }],
  follow: [12.5, 10.8, t => {
    put('desk', desk({ paint: 'on' }));
    // The strokes, each with its time, on a sheet of 600 × 228.
    const X = x => he ? 600 - x : x, line = (d, a, b, c, w = 3.4) => ({ d, a, b, c, w });
    const sun = [X(86), 44], sea = [], cloud = (x, y) => `M${x - 44} ${y + 20}a20 20 0 0 1 4-39a27 27 0 0 1 50-8a22 22 0 0 1 34 21a14 14 0 0 1-2 26z`;
    for (let i = 0; i <= 60; i++) { const x = 40 + i * 5.2; sea.push(`${i ? 'L' : 'M'}${X(x)} ${168 + 6 * Math.sin(i * .62)}`); }
    const c = [X(478), 50], strokes = [line(`M${sun[0] + 28} ${sun[1]}a28 28 0 1 1-56 0a28 28 0 1 1 56 0z`, 3, 3.9, '#f2a900'), line(sea.join(''), 4.4, 5.4, '#2f7fe0'),
      ...[0, 1, 2].map(i => line(`M${X(388 + i * 26)} 156V${110}M${X(388 + i * 26) - 7} 119l7-9l7 9`, 6.1 + i * .3, 6.4 + i * .3, '#5a93ee', 3)), line(cloud(...c), 7.6, 8.5, '#5c6a82'),
      ...[0, 1, 2, 3].map(i => line(`M${c[0] - 30 + i * 20} 82l-4 16`, 9.5 + i * .18, 9.65 + i * .18, '#2f7fe0', 3.4))];
    const label = (w, x, y, a) => `<text x="${x}" y="${y}" opacity="${ease(t, a, a + .25)}">${w}</text>`;
    const swatches = ['#000', '#7f7f7f', '#880015', '#ed1c24', '#ff7f27', '#fff200', '#22b14c', '#00a2e8', '#3f48cc', '#a349a4', '#fff', '#c3c3c3', '#b97a57', '#ffaec9', '#ffc90e', '#efe4b0', '#b5e61d', '#99d9ea', '#7092be', '#c8bfe7'], more = g('E70D', 'style="font-size:8px"');
    put('win', win('paint', say('ללא שם - צייר', 'Untitled - Paint'), 'paint', [92, 12, 656, 378], `<div class="menu"><span>${say('קובץ', 'File')}</span><span>${say('עריכה', 'Edit')}</span><span>${say('תצוגה', 'View')}</span>${g('E74E')}${g('E72D')}${g('E7A7', 'style="color:#a5a9b1"')}${g('E7A6', 'style="color:#a5a9b1"')}<i style="flex:1"></i>${g('E713')}</div><div class="ribbon"><div><span class="one"><svg viewBox="0 0 24 20"><path d="M2 2h20v16H2z" stroke-dasharray="3 2.4"/></svg>${more}</span>${say('בחירה', 'Selection')}</div><div><span class="one"><svg viewBox="0 0 24 20"><path d="M8 2H5a3 3 0 0 0-3 3v10a3 3 0 0 0 3 3h14a3 3 0 0 0 3-3V5a3 3 0 0 0-3-3h-3"/><path d="M5 15l5-5 4 4 2-2 3 3" stroke="#1a86d9"/></svg>${more}</span>${say('תמונה', 'Image')}</div><div><span class="t">${g('E70F', 'style="color:#c98a14"')}${g('E75C', 'style="color:#d9574a"')}${g('E771', 'style="color:#2b6cb8"')}${g('EF3C', 'style="color:#1a86d9"')}${g('E8D2')}${g('E71E')}</span>${say('כלים', 'Tools')}</div><div><span class="one brush">${g('E790')}${more}</span>${say('מברשות', 'Brushes')}</div><div><span class="one"><svg viewBox="0 0 24 20"><circle cx="8" cy="7" r="5.5" stroke="#1a86d9"/><path d="M10 8h11v10H10z" fill="#fbfcfe"/></svg>${more}</span>${say('צורות', 'Shapes')}</div><div><span class="c2"><b style="background:#000"></b><b style="background:#fff"></b></span><span class="t cs">${[0, 1, 2, 3, 4, 5, 6, 7, 8, 9].map(i => `<b style="background:${swatches[i]}"></b><b style="background:${swatches[i + 10]}"></b>`).join('')}</span>${say('צבעים', 'Colors')}</div><div><span class="one"><svg viewBox="0 0 24 20"><path d="M12 2l9 5-9 5-9-5zM3 11l9 5 9-5M3 14.500l9 5 9-5"/></svg></span>${say('שכבות', 'Layers')}</div></div><div class="board"><svg id="sheet" viewBox="0 0 632 205" preserveAspectRatio="xMidYMid meet" direction="ltr"><g transform="translate(16 0)">${strokes.map((s, i) => t > s.a ? `<path id="s${i}" d="${s.d}" fill="${i === 0 ? `rgb(255 214 92/${ease(t, 3.8, 4.1) * .8})` : i === 5 ? `rgb(214 228 250/${ease(t, 8.4, 8.8)})` : 'none'}" stroke="${s.c}" stroke-width="${s.w}" stroke-linecap="round" stroke-linejoin="round" pathLength="1" stroke-dasharray="${clamp((t - s.a) / (s.b - s.a)) >= 1 ? 'none' : `${ease(t, s.a, s.b)} 2`}"/>` : '').join('')}${label(say('שמש', 'Sun'), sun[0], 93, 4)}${label(say('ים', 'Sea'), X(196), 150, 5.5)}${label(say('אדים', 'Vapor'), X(330), 136, 7.1)}${label(say('ענן', 'Cloud'), c[0], 55, 8.7)}${label(say('גשם', 'Rain'), c[0] + (he ? -4 : 4), 118, 10.3)}</g></svg></div>`));
    // Kitte's pointer holds the brush.
    let p = null; const box = layer('sheet').getBoundingClientRect(), z = Math.min(box.width / 632, box.height / 205), ox = box.x + (box.width - 632 * z) / 2, oy = box.y + (box.height - 205 * z) / 2;
    const tip = (s, k) => { const e = scenes.probe ||= document.createElementNS('http://www.w3.org/2000/svg', 'path'); e.setAttribute('d', s.d); const q = e.getPointAtLength(e.getTotalLength() * k); return { x: ox + (q.x + 16) * z, y: oy + q.y * z }; };
    let last = kitePlace, until = 2.4;
    for (const s of strokes) { if (t < s.a) { p = arc(last, tip(s, 0), ease(t, Math.max(until, s.a - .6), s.a)); break; } if (t < s.b) { p = tip(s, ease(t, s.a, s.b)); break; } last = tip(s, 1); until = s.b; }
    put('over', capsule(t, [[.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [2.1, say('מקשיב ומבצע', 'Listening and working'), 'voice', 'work'], [11.5, say('הציור מוכן', 'The drawing is ready'), '', '']])
      + kitePointer(t, p || last, ease(t, 2.3, 2.6) * (1 - ease(t, 11.4, 11.7)))
      + [[say('קייט, תצייר את מה שאני מסביר', 'Kitte, draw while I explain'), .4, 1.4, 1.9], [say('אז השמש מחממת את הים', 'So the sun warms the sea'), 2.6, 4.2, 5.2], [say('והמים עולים והופכים לענן', 'The water rises and makes a cloud'), 5.7, 7.4, 8.5], [say('ואז יורד גשם', 'And then it rains'), 9, 9.9, 11.2]].map(x => said(t, ...x, 112)).join(''));
  }],
  text: [9.5, 4.9, t => {
    put('desk', desk({ notepad: 'on' }));
    const long = [say('שלום לכולם, רציתי לעדכן אתכם שהמפגש', 'Hi everyone, I wanted to let you know that'), say('שתכננו ליום שלישי נדחה בסוף ליום חמישי,', 'the meeting we planned for Tuesday has been'), say('באותה שעה. נתראה!', 'moved to Thursday, at the same time.')];
    const short = say('המפגש נדחה ליום חמישי, באותה שעה.', 'The meeting moved to Thursday, same time.'), other = say('The meeting moved to Thursday, same time.', 'La reunión pasa al jueves, a la misma hora.');
    const one = 4, two = 7.4, drag = ease(t, .55, 1.45), now = t < one ? 0 : t < two ? 1 : 2, see = now === 0 ? 1 - ease(t, one - .2, one) : now === 1 ? ease(t, one, one + .3) * (1 - ease(t, two - .2, two)) : ease(t, two, two + .3);
    const upto = drag * 3, rows = now === 0 ? long : [now === 1 ? short : other];
    const html = rows.map((l, i) => { const k = now ? 1 : clamp(upto - i), n = Math.round(l.length * k); return `<div id="l${i}" ${now === 2 && he ? 'dir="ltr"' : ''}><span class="${n ? 'sel' : ''}">${l.slice(0, n)}</span>${l.slice(n)}</div>`; }).join('');
    put('win', notepad('note', say('מכתב', 'Letter'), [150, 62, 540, 286], `<div style="opacity:${see}">${html}</div>`, rows.join(' ').length));
    if (!scenes.lines) { scenes.lines = [0, 1, 2].map(i => ({ a: at('l' + i, 0, .6), w: document.querySelector('#l' + i).textContent, b: 0 })); scenes.lines.forEach(l => l.b = l.a.x + (he ? -1 : 1) * wide(l.w, '400 17px "Segoe UI Variable Text","Segoe UI",-apple-system,sans-serif')); }
    const L = scenes.lines, i = Math.min(2, Math.floor(upto)), p = drag <= 0 ? way(t, { x: L[0].a.x + (he ? -90 : 90), y: 330 }, [[.05, .5, L[0].a]]) : { x: L[i].a.x + (L[i].b - L[i].a.x) * (upto - i), y: L[i].a.y };
    put('over', capsule(t, [[.2, say('מקשיב', 'Listening'), 'voice', 'voice'], [2.7, say('כותב מחדש', 'Rewriting'), 'dots', 'work'], [one, say('מקשיב', 'Listening'), 'voice', 'voice'], [6.2, say('מתרגם', 'Translating'), 'dots', 'work'], [two, say('מוכן', 'Done'), '', '']])
      + mouse(t, p, 1 - ease(t, 2, 2.4)) + said(t, say('תקצר', 'Make it shorter'), 1.8, 2.3, 3.2, 112) + said(t, say('ועכשיו באנגלית', 'Now in Spanish'), 5.2, 5.8, 6.7, 112));
  }],
  tell: [9.5, 8.7, t => {
    const done = 7.6, part = clamp(.38 + .62 * (t - .2) / (done - .2)), full = t > done, open = spring(t, 2.7, .35), note = say('רשימת קניות: עגבניות, בזיליקום, לחם, זיתים וגבינה.', 'Shopping list: tomatoes, basil, bread, olives and cheese.'), typed = note.slice(0, Math.round(clamp((t - 3.3) / 3.6) * note.length));
    put('desk', desk({ edge: t > 2.7 ? 'bg' : 'on', ...(t > 2.7 ? { notepad: 'on' } : {}) }));
    const count = t => Math.round(part * 980), left = Math.max(2, Math.round((1 - part) * 60));
    put('win', win('edge', say('הסרטונים שלי', 'My videos'), 'edge', [96, 24, 560, 372], `<div class="menu">${g(say('E72A', 'E72B'))}${g('E72C')}<span class="url">${g('E72E')}videos.example.com</span>${g('E896', 'id="dl" style="color:#0067c0"')}${g('E712')}</div><div class="site">${say('הסרטונים שלי', 'My videos')}<svg viewBox="0 0 500 220" preserveAspectRatio="none"><rect width="238" height="132" rx="9" fill="#bfe3c4"/><path d="M0 104q60-52 120-14t118-22v55a9 9 0 0 1-9 9H9a9 9 0 0 1-9-9z" fill="#5fae74"/><circle cx="188" cy="34" r="15" fill="#ffd45e"/><path d="M106 50v36l31-18z" fill="#fff"/><rect x="262" width="238" height="132" rx="9" fill="#c4dcf5"/><path d="M262 96q60 26 120 0t118 0v27a9 9 0 0 1-9 9H271a9 9 0 0 1-9-9z" fill="#5f98d8"/><path d="M368 50v36l31-18z" fill="#fff"/></svg></div><div class="down" style="inset-inline-end:16px;top:74px"><h5>${say('הורדות', 'Downloads')}${g('E8B7')}</h5><div><img src="${icon('mp4')}"><section><b style="font-weight:500">garden-video.mp4</b>${full ? `<small class="ok">${say('פתיחת הקובץ', 'Open file')}</small>` : `<s><i style="width:${part * 100}%"></i></s><small>${say(`${count()} מתוך 980 מ״ב · נותרו ${left} שניות`, `${count()} of 980 MB · ${left} seconds left`)}</small>`}</section></div></div>`, { tab: true, kind: 'edge' })
      + (open > .001 ? notepad('list', say('קניות', 'Shopping'), [372, 214, 436, 206], `${typed}${t % 1 < .5 || (t > 3.3 && t < 6.9) ? '<i class="caret"></i>' : ''}`, typed.length, { k: open }) : ''));
    put('over', capsule(t, [[.15, say('מקשיב', 'Listening'), 'voice', 'voice'], [1.9, say('אגיד לך', 'I’ll tell you'), '', ''], [3.5]]) + card(t, say('ההורדה הסתיימה', 'The download is done'), 27, 292, done + .35, 99, he ? 77 : 23) + said(t, say('תגיד לי כשההורדה נגמרת', 'Tell me when the download is done'), .3, 1.4, 2.1, 112));
  }],
  teach: [12.5, 5, t => {
    const mine = [2.2, 3.1, 4], its = [8.9, 9.5, 10.1], again = t > 7.1, hits = again ? its : mine, n = hits.filter(x => t > x).length, names = [[say('דוח חדש', 'New report'), 'E710'], [say('השבוע שעבר', 'Last week'), 'E787'], [say('שמירה כ-PDF', 'Save as PDF'), 'EA90']];
    put('desk', desk({ reports: 'on' }));
    const s = spring(t, hits[0], .5), saved = spring(t, hits[2] + .1, .35);
    put('win', win('rep', say('דוחות', 'Reports'), 'reports', [130, 40, 580, 354], `<div class="rep"><div class="cmds">${names.map(([w, c], i) => `<span id="c${i}" class="${n > i ? 'on' : ''}" style="${t > hits[i] && t < hits[i] + .13 ? 'transform:scale(.96)' : ''}">${g(c)}${w}</span>`).join('')}</div><div class="sheet"><h5 style="opacity:${n ? 1 : .25}">${n ? say('דוח שבועי', 'Weekly report') : say('אין דוח פתוח', 'No open report')}</h5><small style="opacity:${n > 1 ? 1 : 0}">${say('השבוע שעבר, 6–12 בספטמבר', 'Last week, September 6 to 12')}</small><div class="bars">${[42, 64, 51, 80, 70, 34, 22].map((h, i) => `<i style="height:${n ? h * spring(t, hits[0] + i * .04, .5) * (n > 1 ? 1 : .55) : 0}px;opacity:${n > 1 ? 1 : .45}"></i>`).join('')}</div></div>${saved > .001 ? `<div class="saved" style="opacity:${saved};transform:translateY(${8 * (1 - saved)}px)"><img src="${icon('pdf')}">${say('דוח שבועי.pdf', 'Weekly report.pdf')}${g('E73E')}</div>` : ''}</div>`));
    const c = i => at('c' + i, .52, .62), hand = way(t, { x: he ? W - 120 : 120, y: 420 }, mine.map((x, i) => [x - .75 + (i ? .1 : 0), x - .08, c(i)])), kp = way(t, kitePlace, its.map((x, i) => [x - (i ? .45 : .6), x - .06, c(i)]));
    put('over', capsule(t, [[.15, say('מקשיב', 'Listening'), 'voice', 'voice'], [1.7, say('מסתכל ולומד', 'Watching and learning'), 'eye', 'voice'], [5.7, say('למדתי איך להכין דוח', 'I learned how to make a report'), '', ''], [7, say('מקשיב', 'Listening'), 'voice', 'voice'], [8.3, say('מכין את הדוח', 'Making the report'), 'dots', 'work'], [10.7]])
      + mouse(t, hand, ease(t, 1.1, 1.4) * (1 - ease(t, 4.7, 5)), mine.findLast(x => t > x)) + kitePointer(t, kp, ease(t, 8.1, 8.3) * (1 - ease(t, 10.6, 10.9)), its)
      + card(t, say('הדוח מוכן', 'The report is ready'), 26, 168, 10.8)
      + said(t, say('תראה איך אני מכין דוח', 'Watch how I make a report'), .3, 1.3, 1.8, 112) + said(t, say('סיימתי', 'I’m done'), 4.6, 4.9, 5.5, 112) + said(t, say('תכין את הדוח השבועי', 'Make the weekly report'), 7.2, 8, 8.5, 112));
  }],
  cards: [1, 0, () => {
    const rows = say([['1001', 'אבי לוי', '1,250'], ['1002', 'רונית כהן', '560'], ['1004', 'דנה שגיא', '505'], ['1009', 'נועם זיו', '1,250']], [['1001', 'Avi Levi', '1,250'], ['1002', 'Ronit Cohen', '560'], ['1004', 'Dana Sagi', '505'], ['1009', 'Noam Ziv', '1,250']]);
    const list = (h, l) => `<h3>${h}</h3>${l.map(x => `<li>${x}</li>`).join('')}`, steps = (h, l) => `<h3>${h}</h3><ol>${l.map((x, i) => `<li><i>${i + 1}</i>${x}</li>`).join('')}</ol>`;
    const all = { table: `<h3>${say('הזמנות מעל 500 ₪', 'Orders over $500')}</h3><table><tr>${say(['מספר', 'לקוח', 'סכום ₪'], ['No.', 'Customer', 'Total $']).map(x => `<th>${x}</th>`).join('')}</tr>${rows.map(r => `<tr>${r.map(x => `<td>${x}</td>`).join('')}</tr>`).join('')}</table><b>${say('סך הכול: 4 הזמנות · 3,565 ₪', 'Total: 4 orders · $3,565')}</b>`,
      'done-list': list(...say(['סיימתי את המיילים', ['12 מיילים סווגו לפי קטגוריה', '4 משימות נוספו ל־To Do', '2 סומנו בדגל למחר']], ['The emails are done', ['12 emails sorted by category', '4 tasks added to To Do', '2 flagged for tomorrow']])),
      steps: steps(...say(['איך מחברים מדפסת', ['פותחים את ״הגדרות״', 'Bluetooth ומכשירים › מדפסות', 'לוחצים על ״הוסף מכשיר״']], ['How to add a printer', ['Open Settings', 'Bluetooth & devices › Printers', 'Choose Add device']])) };
    put('over', Object.entries(all).map(([n, h], i) => `<div class="card" id="card-${n}" style="font-size:21px;left:${20 + i * 370}px;top:40px;box-shadow:none">${h}</div>`).join(''));
  }],
};
if (scene === 'draw') window.ready = fetch('../media/cat.json').then(r => r.json()).then(cat => {
  const doc = new DOMParser().parseFromString(cat.steps.at(-1).svg.replace('<svg ', '<svg xmlns="http://www.w3.org/2000/svg" '), 'image/svg+xml').documentElement;
  const keep = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); keep.style.cssText = 'position:absolute;visibility:hidden'; document.body.append(keep);
  scenes.defs = doc.querySelector('defs').outerHTML.replaceAll(' xmlns="http://www.w3.org/2000/svg"', ''); whole = 0;
  shapes = [...doc.children].filter(e => e.tagName !== 'defs').flatMap(e => e.tagName === 'g' ? [...e.children] : [e]).filter(e => e.getTotalLength || document.createElementNS('http://www.w3.org/2000/svg', e.tagName).getTotalLength).map(e => {
    const el = document.importNode(e, true); keep.append(el); const long = el.getTotalLength(), cost = 14 + Math.sqrt(long) * 2.2, from = whole; whole += cost;
    return { el, long, cost, from, fill: e.getAttribute('fill') || '#000', stroke: e.getAttribute('stroke'), width: e.getAttribute('stroke-width') || 1, html: e.outerHTML.replace(' xmlns="http://www.w3.org/2000/svg"', '') };
  });
});
window.info = { seconds: scenes[scene][0], still: scenes[scene][1], width: W, height: H };
/** Draws one moment, and waits until every picture and letter in it is there. */
window.draw = async t => { await window.ready; scenes[scene][2](t); await Promise.all([document.fonts.ready, ...[...document.images].filter(i => !i.complete || !i.naturalWidth).map(i => i.decode().catch(() => {}))]); };
const fonts = Promise.all(['500 14px Rubik', '600 19px Rubik', '700 19px Rubik', '400 14px Rubik'].map(f => document.fonts.load(f, 'אa')));
window.go = fonts.then(() => window.draw(+Q.get('t') || 0));
