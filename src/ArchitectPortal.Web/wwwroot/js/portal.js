(() => {
  'use strict';
  const body = document.body;

  document.addEventListener('change', e => {
    const input = e.target;
    if (input.matches('[data-autosubmit]') && input.files.length) {
      input.closest('label').classList.add('disabled');
      input.form.requestSubmit();
    }
  });
  document.addEventListener('click', e => {
    const copy = e.target.closest('[data-copy-from]');
    if (copy) document.getElementById(copy.dataset.copyTo).value = document.getElementById(copy.dataset.copyFrom).value;
    if (e.target.closest('[data-print]')) window.print();
  });
  // A second click must not send the same form twice.
  document.addEventListener('submit', e => {
    if (e.target.method !== 'post') return;
    if (e.target.dataset.sent) { e.preventDefault(); return; }
    e.target.dataset.sent = '1';
  });
  window.addEventListener('pageshow', () => document.querySelectorAll('form[data-sent]').forEach(f => delete f.dataset.sent));

  // Tabs. The open tab is kept in the address, so a refresh returns to it, and is carried over a form that comes
  // back to the same page.
  const tab = id => document.getElementById('open-' + id);
  const open = id => { const t = tab(id); if (t && !t.classList.contains('active')) t.click(); };
  const openTabs = root => [...root.querySelectorAll('[data-bs-toggle="tab"].active')].map(t => t.id.slice(5));
  document.addEventListener('shown.bs.tab', e => {
    if (e.target.closest('.page-tabs')) {
      history.replaceState(null, '', '#t-' + e.target.id.slice(5));
      e.target.scrollIntoView({ block: 'nearest', inline: 'center' });
    }
    chat();
  });
  document.addEventListener('submit', e => {
    if (e.target.method === 'post' && !e.defaultPrevented) sessionStorage.setItem('tabs', JSON.stringify({ page: location.pathname, open: openTabs(document) }));
  });
  // A field that is not filled in may be on another tab: show it, so that the browser can point to it.
  document.addEventListener('invalid', e => {
    const pane = e.target.closest('.tab-pane');
    if (!pane || pane.classList.contains('active')) return;
    e.preventDefault();
    if (document.querySelector('.tab-pane.active :invalid')) return;
    open(pane.id.slice(5));
    setTimeout(() => e.target.reportValidity(), 200);
  }, true);
  document.addEventListener('click', e => {
    const next = e.target.closest('[data-next-tab]');
    if (!next) return;
    const missing = next.closest('.tab-pane').querySelector(':invalid');
    if (missing) missing.reportValidity(); else open(next.dataset.nextTab);
  });
  function firstTabs() {
    const back = JSON.parse(sessionStorage.getItem('tabs') || '{}');
    sessionStorage.removeItem('tabs');
    if (location.hash.startsWith('#t-')) open(location.hash.slice(3)); else if (back.page === location.pathname) back.open.forEach(open);
  }

  // Vuexy's icons: each <i data-feather> becomes a drawing. The parts that update live are remembered as the
  // server sent them, so that the drawings do not count as a change.
  const content = el => el.innerHTML.replace(/(name="__RequestVerificationToken"[^>]*value=")[^"]*/g, '$1');
  const sent = new Map();
  const remember = el => sent.set(el.id, content(el));
  document.querySelectorAll('[data-live]').forEach(remember);
  const icons = () => { if (window.feather) feather.replace({ width: 14, height: 14 }); };
  icons();

  const chat = () => { const c = document.getElementById('messages'); if (c) c.scrollTop = c.scrollHeight; };
  chat();
  firstTabs();

  if (!body.dataset.hub || !window.signalR) return;

  const bell = document.querySelector('[data-bell]');
  async function refreshBell() {
    const r = await fetch(body.dataset.count, { headers: { Accept: 'application/json' } });
    if (!r.ok || r.redirected) return;
    const n = await r.json();
    bell.textContent = n > 99 ? '99+' : n;
    bell.hidden = n === 0;
  }

  const busy = el => el.contains(document.activeElement) && document.activeElement.matches('input,textarea,select')
    || [...el.querySelectorAll('textarea,input:not([type=hidden]):not([type=checkbox])')].some(i => i.value !== i.defaultValue)
    || el.querySelector('details[open]');

  // Swaps in the parts marked data-live, and leaves alone any part where someone is typing.
  async function refreshPage() {
    const r = await fetch(location.href);
    if (!r.ok || r.redirected) return;
    const fresh = new DOMParser().parseFromString(await r.text(), 'text/html');
    let skipped = false;
    document.querySelectorAll('[data-live]').forEach(old => {
      const now = fresh.getElementById(old.id);
      if (!now || content(now) === sent.get(old.id)) return;
      if (busy(old)) { skipped = true; return; }
      remember(now);
      const shown = openTabs(old);
      old.replaceWith(document.importNode(now, true));
      shown.forEach(open);
    });
    icons();
    chat();
    note(skipped);
  }
  function note(skipped) {
    document.querySelector('.live-note')?.remove();
    const d = document.createElement('div');
    d.className = 'alert alert-info live-note';
    d.setAttribute('role', 'status');
    d.textContent = skipped ? 'This request changed. Refresh the page when you have finished typing.' : 'This request was just updated.';
    body.append(d);
    setTimeout(() => d.remove(), skipped ? 15000 : 4000);
  }

  let timer;
  const later = () => { clearTimeout(timer); timer = setTimeout(() => refreshPage().catch(() => {}), 300); };
  const shown = document.querySelector('[data-request]')?.dataset.request;
  const hub = new signalR.HubConnectionBuilder().withUrl(body.dataset.hub).withAutomaticReconnect().configureLogging(signalR.LogLevel.Error).build();
  hub.on('requestChanged', id => { if (String(id) === shown) later(); });
  hub.on('notified', () => { refreshBell().catch(() => {}); if (document.getElementById('notifications')) later(); });
  hub.onreconnected(() => { refreshBell().catch(() => {}); if (shown) later(); });
  hub.start().catch(() => {});
  refreshBell().catch(() => {});
})();
