// Draws the films with a headless Chromium (Edge on Windows), frame by frame:
//   node render.mjs <browser> <art folder> <out folder> film|still|sheet [scene,scene] [en,he]
// The scenes around-ask ... around-end are the frames that whole.sh puts around the films.
// BIG=2 in the environment draws them twice as large, for a film that comes close to them.
// `art` holds the icons and the wallpaper that icons.ps1 took from this Windows.
import { spawn } from 'node:child_process';
import { createServer } from 'node:http';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { extname, join, normalize, resolve } from 'node:path';

const [browser, art, out, mode = 'film', scenes = 'ask,work,approve,draw,follow,text,tell,teach,cards', langs = 'en,he'] = process.argv.slice(2);
const root = resolve(import.meta.dirname, '../..'), types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.png': 'image/png', '.jpg': 'image/jpeg', '.woff': 'font/woff' };
const server = createServer((q, r) => {
  const path = normalize(decodeURIComponent(new URL(q.url, 'http://x').pathname));
  const file = path.replaceAll('\\', '/').startsWith('/art/') ? join(resolve(art), path.slice(5)) : join(root, path);
  try { const data = readFileSync(file); r.writeHead(200, { 'content-type': types[extname(file)] || 'application/octet-stream' }); r.end(data); } catch { if (!path.endsWith('favicon.ico')) console.error('missing', path); r.writeHead(404); r.end(); }
}).listen(0, '127.0.0.1');
await new Promise(r => server.once('listening', r));
const home = `http://127.0.0.1:${server.address().port}/tools/windows-film/film.html?art=/art`, profile = mkdtempSync(join(tmpdir(), 'kite-film-'));
const app = spawn(browser, ['--headless', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--hide-scrollbars', '--force-color-profile=srgb', '--disable-extensions', 'about:blank'], { stdio: 'ignore' });
// The browser writes the address of its door into its own folder.
let door; for (let i = 0; i < 300 && !door; i++) { await new Promise(r => setTimeout(r, 100)); try { door = readFileSync(join(profile, 'DevToolsActivePort'), 'utf8').split('\n'); } catch {} }
if (!door?.[1]) throw new Error('the browser did not open');
const address = `ws://127.0.0.1:${door[0].trim()}${door[1].trim()}`;
const ws = new WebSocket(address); await new Promise((ok, no) => { ws.onopen = ok; ws.onerror = no; });
let n = 0; const waiting = new Map();
ws.onmessage = e => { const m = JSON.parse(e.data), w = waiting.get(m.id); if (!w) return; waiting.delete(m.id); m.error ? w[1](new Error(m.error.message)) : w[0](m.result); };
const send = (method, params = {}, sessionId) => new Promise((ok, no) => { waiting.set(++n, [ok, no]); ws.send(JSON.stringify({ id: n, method, params, sessionId })); });
const { targetId } = await send('Target.createTarget', { url: 'about:blank' }), { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
const page = (m, p) => send(m, p, sessionId);
const run = async expression => { const r = await page('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text); return r.result.value; };
const picture = async (format, clip, clear) => { if (clear) await page('Emulation.setDefaultBackgroundColorOverride', { color: { r: 0, g: 0, b: 0, a: 0 } }); return Buffer.from((await page('Page.captureScreenshot', { format, ...(format === 'jpeg' ? { quality: 97 } : {}), ...(clip ? { clip: { ...clip, scale: 1 } } : {}) })).data, 'base64'); };

for (const lang of langs.split(',')) for (const scene of scenes.split(',')) {
  const folder = join(out, lang); mkdirSync(folder, { recursive: true });
  if (scene.startsWith('around-')) {
    await page('Emulation.setDeviceMetricsOverride', { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
    await page('Page.navigate', { url: `${home.replace('film.html', 'boards.html')}&of=${scene.slice(7)}&lang=${lang}` });
    for (let i = 0; i < 100 && !(await run('document.readyState === "complete" && !!window.go')); i++) await new Promise(r => setTimeout(r, 50));
    await run('window.go.then(() => 1)'); writeFileSync(join(folder, scene + '.png'), await picture('png')); continue;
  }
  const small = !['ask', 'work', 'approve', 'draw', 'cards'].includes(scene), big = +(process.env.BIG || 1), scale = (small ? 1280 / 840 : scene === 'cards' ? 2 : 1.6) * big;
  await page('Emulation.setDeviceMetricsOverride', { width: small ? 840 : 1120, height: small ? 525 : 700, deviceScaleFactor: scale, mobile: false });
  await page('Page.navigate', { url: `${home}&scene=${scene}&lang=${lang}` });
  for (let i = 0; i < 100 && !(await run('document.readyState === "complete" && !!window.go')); i++) await new Promise(r => setTimeout(r, 50));
  await run('window.go.then(() => 1)');
  const info = await run('window.info');
  if (scene === 'cards') {
    for (const c of await run(`[...document.querySelectorAll('.card')].map(e => { const r = e.getBoundingClientRect(); return { id: e.id, x: r.x, y: r.y, width: r.width, height: r.height } })`)) { const { id, ...clip } = c; writeFileSync(join(folder, id + '.png'), await picture('png', clip, true)); }
    await page('Emulation.setDefaultBackgroundColorOverride', {}); continue;
  }
  const at = async t => { await run(`window.draw(${t}).then(() => 1)`); return picture('jpeg'); };
  if (mode !== 'film') {
    const times = mode === 'still' ? [info.still] : Array.from({ length: 12 }, (_, i) => +(info.seconds * (i + .5) / 12).toFixed(2));
    for (const t of times) writeFileSync(join(folder, mode === 'still' ? `${scene}.jpg` : `${scene}-${t.toFixed(2).padStart(5, '0')}.jpg`), await at(t));
    console.log(lang, scene, times.length); continue;
  }
  const [w, h] = (small ? [1280, 800] : [1792, 1120]).map(x => x * big), began = Date.now();
  const film = spawn(process.env.FFMPEG || 'ffmpeg', ['-v', 'error', '-y', '-f', 'image2pipe', '-framerate', '30', '-c:v', 'mjpeg', '-i', '-', '-vf', `scale=${w}:${h}:out_color_matrix=bt709:out_range=tv,format=yuv420p`, '-c:v', 'libx264', '-preset', 'slow', '-crf', small ? '23' : '22', '-profile:v', 'high', '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-movflags', '+faststart', '-an', join(folder, `${scene}.mp4`)], { stdio: ['pipe', 'inherit', 'inherit'] });
  const ended = new Promise((ok, no) => film.once('exit', c => c ? no(new Error('ffmpeg ' + c)) : ok()));
  for (let i = 0; i < Math.round(info.seconds * 30); i++) if (!film.stdin.write(await at(i / 30))) await new Promise(r => film.stdin.once('drain', r));
  film.stdin.end(); await ended;
  writeFileSync(join(folder, `${scene}.jpg`), await at(info.still));
  console.log(lang, scene, ((Date.now() - began) / 1000).toFixed(0) + 's');
}
ws.close(); const gone = new Promise(r => app.once('exit', r)); app.kill(); server.close(); await gone; try { rmSync(profile, { recursive: true, force: true, maxRetries: 5 }); } catch {}
process.exit(0);
