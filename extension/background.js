// Keeps the armed tab ticking when it's in the background, keeps the PC awake, and checks the clock.
'use strict';
importScripts('inject.js');

let beat = null, clockAt = 0, misses = 0, lastBadge = '';

const armedState = async () => (await chrome.storage.session.get('armed')).armed || null;

async function clockOffset() {
  // Akamai's public time service. Three tries, keep the quickest answer.
  let best = null;
  for (let i = 0; i < 3; i++) {
    try {
      const sent = Date.now(), t0 = performance.now();
      const text = await (await fetch('https://time.akamai.com/?ms', { cache: 'no-store', credentials: 'omit', signal: AbortSignal.timeout(3000) })).text();
      const trip = performance.now() - t0, server = Number(text) * 1000;
      if (!(server > 1.6e12)) continue;
      if (!best || trip < best.trip) best = { trip, offset: server - (sent + trip / 2) };
    } catch (e) { /* offline or blocked: use the PC clock */ }
  }
  return best && best.trip < 1000 ? best.offset : null;
}

async function refreshClock() {
  clockAt = Date.now();
  const offset = await clockOffset();
  if (offset !== null) await chrome.storage.session.set({ clock: offset });
  return offset;
}

function badge(text) {
  if (text === lastBadge) return;
  lastBadge = text;
  chrome.action.setBadgeText({ text });
}

async function disarm() {
  await chrome.storage.session.remove('armed');
  if (beat) clearInterval(beat);
  beat = null;
  chrome.alarms.clear('beat');
  chrome.power.releaseKeepAwake();
  badge('');
}

async function tick() {
  const armed = await armedState();
  if (!armed) return disarm();
  try {
    const s = await chrome.tabs.sendMessage(armed.tabId, { type: 'tick' });
    misses = 0;
    if (s.phase === 'done' || s.phase === 'off') return disarm();
    const minutes = Math.ceil((s.startAt - Date.now()) / 60000);
    badge(s.phase !== 'countdown' ? 'ON' : minutes > 99 ? Math.round(minutes / 60) + 'h' : Math.max(0, minutes) + 'm');
  } catch (e) {
    // The page is reloading or gone. onUpdated puts things back; give up some time after the big moment.
    misses++;
    badge('!');
    if (Date.now() > armed.options.target + 60000) return disarm();
  }
  if (Date.now() - clockAt > 300000) {
    const offset = await refreshClock();
    if (offset !== null) chrome.tabs.sendMessage(armed.tabId, { type: 'clock', clockOffset: offset }).catch(() => {});
  }
}

function start() {
  chrome.power.requestKeepAwake('display');
  chrome.alarms.create('beat', { periodInMinutes: 0.5 });   // restarts this worker if the browser stops it
  if (!beat) beat = setInterval(tick, 250);
}

chrome.runtime.onMessage.addListener((m, sender, reply) => {
  (async () => {
    if (m.type === 'arm') {
      const old = await armedState();
      if (old && old.tabId !== m.tabId) chrome.tabs.sendMessage(old.tabId, { type: 'off' }).catch(() => {});
      await chrome.storage.session.set({ armed: { tabId: m.tabId, url: m.url, options: m.options } });
      const s = await chrome.tabs.sendMessage(m.tabId, Object.assign({ type: 'arm' }, m.options));
      start();
      return s;
    }
    if (m.type === 'off') {
      const old = await armedState();
      await disarm();
      return old ? chrome.tabs.sendMessage(old.tabId, { type: 'off' }).catch(() => null) : null;
    }
    if (m.type === 'clock') return refreshClock();
  })().then(reply, e => reply({ error: String(e && e.message || e) }));
  return true;
});

chrome.alarms.onAlarm.addListener(async () => { if (await armedState()) start(); else disarm(); });
chrome.runtime.onStartup.addListener(disarm);
chrome.tabs.onRemoved.addListener(async id => { const a = await armedState(); if (a && a.tabId === id) disarm(); });

// If the armed page reloads, set it up again. The browser only allows this while the tab stays on the same site.
chrome.tabs.onUpdated.addListener(async (id, change) => {
  if (change.status !== 'complete') return;
  const armed = await armedState();
  if (!armed || armed.tabId !== id) return;
  try {
    await inject(id, armed.url);
    const s = await chrome.tabs.sendMessage(id, { type: 'status' });
    if (s.phase !== 'idle') return;
    const { clock } = await chrome.storage.session.get('clock');
    await chrome.tabs.sendMessage(id, Object.assign({ type: 'arm' }, armed.options, { clockOffset: clock || 0 }));
  } catch (e) { badge('!'); }
});
