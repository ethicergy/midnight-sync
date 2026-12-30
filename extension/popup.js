'use strict';
const { parseTime, formatTime } = globalThis.MidnightEngine;
const $ = id => document.getElementById(id);
let tab = null, page = null, offset = 0, note = '', key = '';

const pad = n => String(n).padStart(2, '0');
const localText = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate())
  + 'T' + pad(d.getHours()) + ':' + pad(d.getMinutes()) + ':' + pad(d.getSeconds());
const clockText = ms => new Date(ms).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });
const active = () => !!page && (page.phase === 'countdown' || page.phase === 'syncing');

async function ask(message) {
  try { page = await chrome.tabs.sendMessage(tab.id, message); } catch (e) { page = null; }
  return page;
}

async function init() {
  const wanted = Number(new URLSearchParams(location.search).get('tab'));   // used by the tests
  tab = wanted ? await chrome.tabs.get(wanted) : (await chrome.tabs.query({ active: true, currentWindow: true }))[0];
  const url = tab && tab.url && /^https?:/.test(tab.url) ? new URL(tab.url) : null;
  if (!url) { note = 'Open the movie in this tab, then click the icon again.'; draw(); return; }

  key = 'scene:' + url.hostname + url.pathname + (url.searchParams.get('v') || '');
  const saved = await chrome.storage.local.get([key, 'target', 'lag']);
  const newYear = new Date(new Date().getFullYear() + 1, 0, 1);
  $('scene').value = saved[key] || '';
  $('target').value = localText(saved.target > Date.now() ? new Date(saved.target) : newYear);
  $('lag').value = saved.lag || 0;

  try { await inject(tab.id, tab.url); }
  catch (e) { note = "The browser doesn't allow extensions on this page."; draw(); return; }
  await ask({ type: 'status' });
  if (active()) $('target').value = localText(new Date(page.target));
  draw();
  setInterval(async () => { await ask({ type: 'status' }); draw(); }, 250);

  const got = await chrome.runtime.sendMessage({ type: 'clock' });
  if (typeof got === 'number') {
    offset = got;
    const s = Math.abs(got) / 1000;
    $('clock').textContent = s < 0.1 ? 'PC clock matches internet time.'
      : 'PC clock is ' + s.toFixed(2) + ' s ' + (got > 0 ? 'slow' : 'fast') + '. Corrected automatically.';
  } else $('clock').textContent = 'Internet time not reached, using the PC clock.';
}

function save() {
  const target = new Date($('target').value).getTime();
  const values = { lag: Number($('lag').value) || 0 };
  if (key) values[key] = $('scene').value.trim();
  if (target) values.target = target;
  chrome.storage.local.set(values);
}

async function arm(rehearsal) {
  note = '';
  await ask({ type: 'status' });
  const scene = parseTime($('scene').value), now = Date.now() + offset;
  const target = rehearsal ? now + 125000 : new Date($('target').value).getTime();
  if (!page || !page.found) note = 'No movie found. Start it on the page first, then arm.';
  else if (page.ad) note = 'An ad is playing. Arm once the movie itself is showing.';
  else if (!scene) note = "Enter the scene's time, like 2:22:38.95.";
  else if (scene > page.duration) note = 'That scene is past the end of this video (' + formatTime(page.duration) + ').';
  else if (!target || target <= now + 5000) note = 'That moment has already passed. Pick a later one.';
  if (note) return draw();

  if (!rehearsal) save();
  const options = { target, scene, lag: (Number($('lag').value) || 0) / 1000, movieLength: page.duration, clockOffset: offset };
  const s = await chrome.runtime.sendMessage({ type: 'arm', tabId: tab.id, url: tab.url, options });
  if (s && s.error) note = "Couldn't arm: " + s.error;
  else page = s;
  draw();
}

function big(ms) {
  const t = Math.max(0, Math.floor(ms / 1000)), d = Math.floor(t / 86400);
  $('big').textContent = (d ? d + 'd ' : '') + pad(Math.floor(t / 3600) % 24) + ':' + pad(Math.floor(t / 60) % 60) + ':' + pad(t % 60);
}

function draw() {
  const on = active(), now = Date.now() + offset;
  $('site').textContent = page ? page.site : '';
  for (const id of ['scene', 'target', 'lag', 'current', 'rehearse', 'arm']) $(id).disabled = on || !page;
  $('off').disabled = !on;
  $('arm').textContent = on ? 'Armed' : 'Arm';

  if (on) {
    $('when').textContent = 'The scene lands at ' + clockText(page.target);
    const waiting = page.phase === 'countdown';
    big((waiting ? page.startAt : page.target) - now);
    $('caption').textContent = waiting ? 'until the movie starts, at ' + clockText(page.startAt) : 'until the scene';
    $('status').textContent = page.blocked || (waiting && !page.clicked)
      ? 'Click anywhere on the movie page once. The browser needs that before it lets the movie start with sound.'
      : page.message;
    return;
  }

  const scene = parseTime($('scene').value), target = new Date($('target').value).getTime();
  if (scene && target) {
    const start = target - scene * 1000 - (Number($('lag').value) || 0);
    $('when').textContent = 'The movie starts at ' + clockText(start);
    big(start - now);
    $('caption').textContent = start > now ? 'until the movie starts' : 'Already under way. Arm it and it joins at the right spot.';
  } else { $('when').textContent = ''; $('big').textContent = '--:--:--'; $('caption').textContent = ''; }
  $('status').textContent = note || (page && page.message)
    || (!page ? '' : page.found ? 'Movie found (' + formatTime(page.duration) + ').' : 'Start the movie on the page first.');
}

$('current').addEventListener('click', async () => {
  await ask({ type: 'status' });
  if (page && page.found && !page.ad) { note = ''; $('scene').value = formatTime(page.time, 2); save(); }
  else note = 'Pause the movie on the exact moment first.';
  draw();
});
$('arm').addEventListener('click', () => arm(false));
$('rehearse').addEventListener('click', () => arm(true));
$('off').addEventListener('click', async () => { await chrome.runtime.sendMessage({ type: 'off' }); await ask({ type: 'status' }); draw(); });
for (const id of ['scene', 'target', 'lag']) $(id).addEventListener('change', save);
init();
