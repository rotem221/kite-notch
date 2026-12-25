// The address opens in Hebrew or in English: as chosen here before, else as the browser is set,
// else by where the computer's clock is. Nothing is sent anywhere, and the choice stays in the browser.
(() => {
  const key = 'kitte-language', here = document.documentElement.lang;
  const chosen = () => { try { return localStorage.getItem(key); } catch {} };
  // The other language in the menu: from now on it is the one.
  addEventListener('click', e => {
    const link = e.target.closest?.('a[lang]');
    if (link && link.lang !== here) try { localStorage.setItem(key, link.lang); } catch {}
  }, true);
  // Only at the address itself, and not when coming from another page of the site.
  if (here !== 'en' || !document.documentElement.hasAttribute('data-front') || document.referrer.startsWith(location.origin + '/')) return;
  const languages = (navigator.languages?.length ? navigator.languages : [navigator.language || '']).map(l => l.toLowerCase().split('-')[0]);
  const israel = () => { try { return ['Asia/Jerusalem', 'Asia/Tel_Aviv', 'Israel'].includes(Intl.DateTimeFormat().resolvedOptions().timeZone); } catch {} };
  const wanted = chosen() || (languages.includes('he') || languages.includes('iw') || israel() ? 'he' : 'en');
  if (wanted === 'he') location.replace('he/' + location.search + location.hash);
})();
