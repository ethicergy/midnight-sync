// Runs in the movie's tab, and only after you click the extension's icon there.
(function () {
  'use strict';
  if (globalThis.midnightSyncLoaded) return;
  globalThis.midnightSyncLoaded = true;
  const { Engine } = globalThis.MidnightEngine;

  // What differs between sites. Everything else is the standard browser player.
  // adShown: something only visible during an ad. Ads are also spotted by their length, see isMovie().
  const SITES = [
    { name: 'YouTube', host: /(^|\.)youtube\.com$/, adShown: '.html5-video-player.ad-showing' },
    { name: 'Netflix', host: /(^|\.)netflix\.com$/, adShown: '[data-uia="ads-info-container"], [data-uia="ads-info-text"]', pageSeek: true },
    { name: 'Prime Video', host: /(^|\.)(primevideo\.com|amazon\.[a-z.]+)$/, adShown: '.atvwebplayersdk-ad-timer, .atvwebplayersdk-adtimeindicator-text' },
    { name: 'JioHotstar', host: /(^|\.)(hotstar|jiohotstar)\.com$/ },
    { name: 'Disney+', host: /(^|\.)disneyplus\.com$/ },
    { name: 'Max', host: /(^|\.)(max|hbomax)\.com$/ },
    { name: 'Hulu', host: /(^|\.)hulu\.com$/ },
    { name: 'Apple TV', host: /(^|\.)tv\.apple\.com$/ },
    { name: 'SonyLIV', host: /(^|\.)sonyliv\.com$/ },
    { name: 'ZEE5', host: /(^|\.)zee5\.com$/ }
  ];
  const site = SITES.find(x => x.host.test(location.hostname)) || { name: location.hostname };

  let engine = null, clockOffset = 0, movieLength = 0, blocked = false, video = null, searchedAt = 0;

  const shown = el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; };

  // Some players (Disney+, Apple TV) keep their video inside custom elements.
  function collect(node, found, depth) {
    for (const v of node.querySelectorAll('video')) found.push(v);
    if (depth > 6) return found;
    for (const el of node.querySelectorAll('*')) {
      if (!el.localName.includes('-')) continue;
      const inner = el.shadowRoot || (chrome.dom && chrome.dom.openOrClosedShadowRoot(el));
      if (inner) collect(inner, found, depth + 1);
    }
    return found;
  }

  const usable = v => v.readyState > 0 && Number.isFinite(v.duration) && v.duration > 0;
  const isMovie = v => !movieLength || Math.abs(v.duration - movieLength) < Math.max(10, movieLength * 0.02);

  function findVideo() {
    if (video && video.isConnected && usable(video) && shown(video) && isMovie(video)) return video;
    if (Date.now() - searchedAt < 500) return video && video.isConnected ? video : null;
    searchedAt = Date.now();
    const area = v => { const r = v.getBoundingClientRect(); return r.width * r.height; };
    const all = collect(document, [], 0).filter(v => usable(v) && shown(v));
    all.sort((a, b) => isMovie(b) - isMovie(a) || area(b) - area(a));
    video = all[0] || null;
    return video;
  }

  function adShowing() {
    if (!site.adShown) return false;
    return Array.from(document.querySelectorAll(site.adShown)).some(shown);
  }

  const player = {
    read() {
      const v = findVideo();
      if (!v || !usable(v)) return null;
      const ad = adShowing() || !isMovie(v);
      return {
        loaded: !ad, ad, time: v.currentTime,
        playing: !v.paused && !v.ended,
        busy: v.seeking || v.readyState < 3
      };
    },
    play() {
      const v = findVideo();
      if (v) v.play().then(() => { blocked = false; }, e => { if (e.name === 'NotAllowedError') blocked = true; });
    },
    pause() { const v = findVideo(); if (v) v.pause(); },
    seek(seconds) {
      // Netflix stops with an error if its video is moved directly, so netflix-page.js asks its own player.
      if (site.pageSeek) document.dispatchEvent(new CustomEvent('midnight-sync-seek', { detail: String(Math.round(seconds * 1000)) }));
      else { const v = findVideo(); if (v) v.currentTime = seconds; }
    },
    setRate(rate) { const v = findVideo(); if (v) v.playbackRate = rate; }
  };

  const now = () => Date.now() + clockOffset;

  function tick() {
    if (engine && engine.active) engine.step(now(), player);
  }

  function status() {
    const s = player.read(), v = findVideo();
    return {
      site: site.name, found: !!s, ad: !!(s && s.ad), time: s ? s.time : 0, duration: v ? v.duration : 0,
      clicked: navigator.userActivation ? navigator.userActivation.hasBeenActive : true, blocked,
      phase: engine ? engine.phase : 'idle', message: engine ? engine.message : '',
      behind: engine ? engine.behind : 0, target: engine ? engine.target : 0, startAt: engine ? engine.startAt : 0,
      sceneError: engine ? engine.sceneError : null, movieLength
    };
  }

  chrome.runtime.onMessage.addListener((m, sender, reply) => {
    if (m.type === 'arm') {
      clockOffset = m.clockOffset || 0;
      movieLength = m.movieLength || 0;
      blocked = false;
      engine = new Engine(m);
    } else if (m.type === 'off') {
      if (engine && engine.active) engine.off(player);
      movieLength = 0;
    } else if (m.type === 'clock') clockOffset = m.clockOffset;
    tick();
    reply(status());
  });

  setInterval(tick, 100);
})();
