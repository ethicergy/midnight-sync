// Simulated nights. Run with "node extension/tests/engine.test.js", or open engine.test.html in a browser.
(function () {
  'use strict';
  const M = globalThis.MidnightEngine || require('../engine.js');
  const lines = [];
  let failed = 0;
  const check = (ok, name) => { lines.push((ok ? 'ok    ' : 'FAIL  ') + name); if (!ok) failed++; };

  // A pretend web player: takes a moment to seek and to start, and can misbehave like real sites.
  class FakePlayer {
    constructor(o) { Object.assign(this, { pos: 0, rate: 1, playing: false, stall: 0, ad: 0, fastest: 1, noSeek: false, noRate: false, blockPlays: 0 }, o); }
    advance(dt) {
      if (this.ad > 0) { this.ad -= dt; return; }
      if (!this.playing) return;
      const use = Math.min(this.stall, dt);
      this.stall -= use;
      this.pos += (dt - use) * (this.noRate ? 1 : this.rate);
    }
    read() { return { loaded: this.ad <= 0, ad: this.ad > 0, playing: this.playing, busy: this.playing && this.stall > 0, time: this.pos }; }
    play() { if (this.blockPlays > 0) { this.blockPlays--; return; } if (!this.playing) { this.playing = true; this.stall += 0.2; } }
    pause() { this.playing = false; }
    seek(s) { if (!this.noSeek) { this.pos = s; this.stall = 0.9; } }
    setRate(r) { this.rate = r; this.fastest = Math.max(this.fastest, r); }
  }

  const T = 8558.95, midnight = Date.UTC(2026, 11, 31, 18, 30, 0);

  // events: [{at: movie position, pause|ad|stall: seconds}]
  function night(o) {
    const p = new FakePlayer(o.player), e = new M.Engine({ target: midnight, scene: T, lag: o.lag || 0 });
    const events = (o.events || []).slice(), dt = 0.1;
    let resumeAt = null, error = null, startedAt = null, quietRate = 1;
    for (let i = 0; ; i++) {
      const t = -o.before + i * dt;
      if (t > 1) break;
      if (i % (o.every || 1) === 0) e.step(midnight + t * 1000, p);
      if (p.playing && startedAt === null) startedAt = t + T;
      if (t > -118 && t < -1 && e.phase === 'syncing') quietRate = Math.max(quietRate, p.rate);
      if (events.length && e.phase === 'syncing' && p.playing && p.pos >= events[0].at) {
        const ev = events.shift();
        if (ev.pause) { p.pause(); resumeAt = t + ev.pause; }
        if (ev.ad) p.ad = ev.ad;
        if (ev.stall) p.stall = ev.stall;
      }
      if (resumeAt !== null && t >= resumeAt) { p.play(); resumeAt = null; }
      if (Math.abs(t) < dt / 2) error = p.pos - T - (o.lag || 0);
      p.advance(dt);
    }
    return { p, e, error, startedAt, quietRate };
  }
  const lands = (name, o, extra, limit) => {
    const n = night(o);
    check(Math.abs(n.error) < (limit || 0.2) && (!extra || extra(n)), name + ' (error ' + n.error.toFixed(3) + ', jumps ' + n.e.jumps + ', top speed ' + n.p.fastest + ')');
  };

  check(Math.abs(M.parseTime('2:22:38.95') - T) < 1e-9 && M.parseTime('22:38') === 1358, 'reads times');
  check([null, '', 'abc', '-5', '2:75:00', '1:2:3:4'].every(x => M.parseTime(x) === null), 'rejects nonsense times');
  check(M.formatTime(T, 2) === '2:22:38.95' && M.formatTime(59.999, 2) === '0:01:00.00', 'writes times');
  lands('armed early', { before: 9000 }, n => Math.abs(n.startedAt) < 0.2 && n.e.jumps === 0);
  lands('armed early, movie left mid-way by the site', { before: 9000, player: { pos: 500, playing: true } });
  lands('armed late', { before: 3600 }, n => n.e.jumps === 1);
  lands('first play is refused', { before: 9000, player: { blockPlays: 2 } });
  lands('5 min pause, speed alone', { before: 9000, events: [{ at: 1000, pause: 300 }] }, n => n.e.jumps === 0 && n.p.fastest === 1.1 && n.quietRate <= 1.031);
  lands('30 min pause skips the rest', { before: 9000, events: [{ at: 5000, pause: 1800 }] }, n => n.e.jumps >= 1 && n.e.jumps <= 2);
  lands('three ad breaks', { before: 9000, events: [{ at: 1500, ad: 60 }, { at: 4000, ad: 90 }, { at: 7000, ad: 75 }] }, n => n.quietRate <= 1.031);
  lands('ad break in the last two minutes', { before: 9000, events: [{ at: T - 100, ad: 30 }] });
  lands('buffering now and then', { before: 9000, events: [{ at: 2000, stall: 8 }, { at: 8000, stall: 5 }] });
  lands('site ignores speed', { before: 9000, player: { noRate: true }, events: [{ at: 1000, pause: 300 }] }, n => !n.e.speedWorks, 0.35);
  lands('site ignores skipping, 5 min pause', { before: 9000, player: { noSeek: true }, events: [{ at: 1000, pause: 300 }] });
  lands('site ignores skipping, 15 min pause', { before: 9000, player: { noSeek: true }, events: [{ at: 2000, pause: 900 }] }, n => !n.e.seekWorks && n.p.fastest === 1.25);
  lands('slow ticks in a background tab', { before: 3600, every: 3, events: [{ at: 7000, pause: 60 }] });
  lands('200 ms screen delay', { before: 9000, lag: 0.2 });
  const missed = night({ before: 9000, events: [{ at: T - 30, pause: 600 }] });
  check(missed.e.phase === 'done' && missed.e.sceneError === null, 'paused through midnight ends calmly');

  lines.push(failed ? failed + ' FAILED' : 'ALL PASSED');
  if (typeof document !== 'undefined') document.body.textContent = lines.join('\n');
  else { console.log(lines.join('\n')); process.exitCode = failed ? 1 : 0; }
})();
