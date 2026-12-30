// The timing brain, the same idea as src/Core.cs. Knows nothing about web pages, so it can be tested alone.
(function (root) {
  'use strict';
  if (root.MidnightEngine) return;

  const CATCH_UP = 1.1;        // speed used to win back a pause
  const RUSH = 1.25;           // only when a site refuses to skip and 1.1x isn't enough
  const SLOW = 0.95;
  const TRIM = 0.03;           // barely noticeable speed change for small errors
  const QUIET_ZONE = 120;      // no real catching up this close to the scene
  const TRIM_LIMIT = 1.5;
  const DEADBAND = 0.12;
  const SETTLE = 1.5;          // seconds to let the player recover after a jump or start

  function parseTime(text) {
    const parts = String(text || '').trim().replace(',', '.').split(':');
    if (parts.length > 3) return null;
    let total = 0;
    for (let i = 0; i < parts.length; i++) {
      const last = i === parts.length - 1;
      if (!(last ? /^\d+(\.\d*)?$/ : /^\d+$/).test(parts[i])) return null;
      const value = Number(parts[i]);
      if (i > 0 && value >= 60) return null;
      total = total * 60 + value;
    }
    return total <= 7 * 24 * 3600 ? total : null;
  }

  function formatTime(seconds, decimals) {
    const scale = Math.pow(10, decimals || 0);
    const units = Math.round(Math.max(0, seconds) * scale);
    const whole = Math.floor(units / scale);
    const two = n => String(n).padStart(2, '0');
    let text = Math.floor(whole / 3600) + ':' + two(Math.floor(whole / 60) % 60) + ':' + two(whole % 60);
    if (decimals) text += '.' + String(units % scale).padStart(decimals, '0');
    return text;
  }

  function words(seconds) {
    const t = Math.round(Math.abs(seconds));
    if (t < 60) return t + ' s';
    if (t < 3600) return Math.floor(t / 60) + ' min ' + (t % 60) + ' s';
    return Math.floor(t / 3600) + ' h ' + (Math.floor(t / 60) % 60) + ' min';
  }

  /** How many seconds can be won back by speeding up before the quiet zone. */
  const recoverable = toScene => Math.max(0, toScene - QUIET_ZONE) * (CATCH_UP - 1);

  /**
   * player: { read() -> null | {loaded, playing, busy, ad, time}, play(), pause(), seek(s), setRate(r) }
   * Times passed to step() are milliseconds since 1970; everything inside is seconds.
   */
  class Engine {
    constructor(options) {
      this.target = options.target;
      this.scene = options.scene;
      this.lag = options.lag || 0;
      this.phase = 'countdown';          // countdown, syncing, done, off
      this.message = 'Getting the player ready...';
      this.behind = 0;                   // seconds; negative means ahead
      this.speedWorks = true;
      this.seekWorks = true;
      this.sceneError = null;
      this.jumps = 0;
      this.rate = 1;
      this.rateSetAt = -1e15;
      this.seekDelay = 0.3;
      this.samples = [];
      this.quietUntil = 0;
      this.startedAt = 0;
      this.replayAt = 0;
      this.loadedAt = 0;
      this.wasPlaying = false;
      this.measureSeek = false;
      this.rewindTries = 0;
      this.retries = 0;
      this.seekFails = 0;
      this.pendingSeek = null;
      this.catching = null;
    }

    get startAt() { return this.target - (this.scene + this.lag) * 1000; }
    expected(now) { return this.scene + this.lag - (this.target - now) / 1000; }
    get active() { return this.phase === 'countdown' || this.phase === 'syncing'; }

    off(player) {
      if (this.phase === 'syncing') player.setRate(1);
      this.phase = 'off';
      this.message = 'Sync is off. The player is all yours.';
    }

    step(now, player) {
      if (!this.active) return;
      const toScene = (this.target - now) / 1000;
      const s = player.read();
      if (toScene <= 0) return this.finish(player, s);
      if (!s || !s.loaded) {
        this.message = s && s.ad ? 'Ad playing. It will catch up afterwards.' : 'Waiting for the movie to load...';
        this.samples = [];
        this.wasPlaying = false;
        this.loadedAt = 0;
        return;
      }
      if (this.phase === 'countdown') this.countdown(now, player, s);
      else this.sync(now, toScene, player, s);
    }

    finish(player, s) {
      if (this.phase === 'syncing' && s && s.loaded) {
        if (s.playing && !s.busy) this.sceneError = this.behind;
        if (this.rate !== 1) player.setRate(1);
      }
      this.phase = 'done';
      this.message = this.sceneError === null
        ? "Happy New Year! The movie wasn't playing at the big moment."
        : 'Happy New Year! The scene landed within ' + Math.abs(this.sceneError).toFixed(2) + ' s.';
    }

    countdown(now, player, s) {
      if (!this.loadedAt) this.loadedAt = now;
      if (now - this.loadedAt < 1000) return;
      const expected = this.expected(now);
      if (expected < 0) {
        if (s.playing) player.pause();
        else if (s.time > 0.5 && this.rewindTries < 3 && now - this.replayAt > 3000) {
          this.rewindTries++;
          this.replayAt = now;
          player.seek(0);
        }
        this.message = 'Armed. The movie will start by itself.';
        return;
      }
      if (Math.abs(expected - s.time) > 1) this.seekTo(player, expected, expected - s.time, 0);
      if (!s.playing) player.play();
      this.phase = 'syncing';
      this.startedAt = now;
      this.wasPlaying = true;
      this.restart(now);
      this.message = 'Playing.';
    }

    seekTo(player, position, before, after) {
      const to = Math.max(0, position + this.seekDelay);
      this.pendingSeek = { before, after };   // how far behind we were, and should be now
      this.measureSeek = after === 0;
      this.jumps++;
      player.seek(to);
    }

    restart(now) {
      this.samples = [];
      this.quietUntil = now + SETTLE * 1000;
      this.catching = null;
    }

    sync(now, toScene, player, s) {
      const behindNow = this.expected(now) - s.time;

      if (!s.playing) {
        this.wasPlaying = false;
        this.samples = [];
        const since = now - this.startedAt;
        if (since < 5000) {
          // Nobody pauses a movie in its first seconds: our own start didn't take, so press play again.
          if (since > 500 && now - this.replayAt > 700) { this.replayAt = now; player.play(); }
          return;
        }
        this.behind = behindNow;
        this.message = this.pausedMessage(toScene);
        return;
      }

      if (!this.wasPlaying) {
        this.wasPlaying = true;
        this.retries = 0;
        this.behind = behindNow;
        this.restart(now);
        if (Math.abs(behindNow) > TRIM_LIMIT) return this.correct(now, toScene, player);
      }

      if (s.busy) {
        // Buffering: the clock is standing still, so measure again once it moves.
        this.samples = [];
        this.catching = null;
        this.quietUntil = Math.max(this.quietUntil, now + 700);
        this.message = 'Buffering...';
        return;
      }
      if (now < this.quietUntil) return;

      if (this.pendingSeek !== null) {
        // Did the jump happen? Some players quietly ignore them.
        const { before, after } = this.pendingSeek;
        const landed = Math.abs(behindNow - after) < Math.abs(behindNow - before);
        this.pendingSeek = null;
        if (landed) this.seekFails = 0;
        else {
          this.measureSeek = false;
          if (++this.seekFails >= 2) this.seekWorks = false;
        }
      }

      const last = this.samples[this.samples.length - 1];
      if (last && Math.abs(last.behind - behindNow) > 1.2) this.restart(now);
      this.samples.push({ at: now, behind: behindNow });
      while (now - this.samples[0].at > 1000) this.samples.shift();
      // A tab in the background gets fewer ticks, so only the time span has to be long enough.
      if (this.samples.length < 3 || now - this.samples[0].at < 600) return;
      this.behind = Math.min(...this.samples.map(x => x.behind));

      if (this.measureSeek) {
        this.measureSeek = false;
        this.seekDelay = Math.max(0, Math.min(5, this.seekDelay + this.behind));
      }
      this.correct(now, toScene, player);
    }

    correct(now, toScene, player) {
      const behind = this.behind, size = Math.abs(behind);

      // The last few seconds belong to the movie.
      if (toScene < 3 && size < 3) return this.applyRate(now, player, 1);

      if (size <= TRIM_LIMIT) {
        this.catching = null;
        if (!this.speedWorks && this.seekWorks && size > 0.3 && toScene > 10 && this.retries < 2) {
          this.retries++;
          return this.jump(now, player, size);
        }
        const trimming = this.rate !== 1 && Math.abs(this.rate - 1) <= TRIM + 0.001;
        if (this.rate >= CATCH_UP && behind > 0.15 && toScene > QUIET_ZONE) this.applyRate(now, player, this.rate);
        else if (size > DEADBAND || (trimming && size > 0.03 && Math.sign(behind) === Math.sign(this.rate - 1))) {
          this.applyRate(now, player, behind > 0 ? 1 + TRIM : 1 - TRIM);
        } else this.applyRate(now, player, 1);
        this.message = size < 0.5 ? 'Playing, in sync.' : 'Playing, fine-tuning.';
        return;
      }

      if (behind < 0) {
        if (this.seekWorks && (size > 5 || toScene < QUIET_ZONE)) return this.jump(now, player, size);
        this.applyRate(now, player, this.seekWorks ? SLOW : 0.8);
        this.message = words(size) + ' ahead, easing off.';
        return;
      }

      this.checkSpeed(now);
      const can = this.speedWorks ? recoverable(toScene) : 0;
      if (behind > can + (this.rate === CATCH_UP ? 2 : 0)) {
        if (this.seekWorks) return this.jump(now, player, behind - this.keep(can));
        this.applyRate(now, player, this.speedWorks ? RUSH : 1);
        const enough = this.speedWorks && behind <= toScene * (RUSH - 1);
        this.message = enough
          ? "This site won't let me skip, so it's playing at 1.25x to catch up."
          : "This site won't let me skip. Drag its slider to " + formatTime(this.expected(now)) + '.';
        return;
      }
      this.applyRate(now, player, CATCH_UP);
      if (!this.catching && now >= this.quietUntil) this.catching = { at: now, behind };
      this.message = words(behind) + ' behind, catching up at 1.1x (about ' + words(behind / (CATCH_UP - 1)) + ').';
    }

    // Keep a little slack, so the part left to speed really is recovered in time.
    keep(can) { return can < 3 ? 0 : can * 0.95; }

    checkSpeed(now) {
      if (!this.catching || this.rate !== CATCH_UP) return;
      const ran = (now - this.catching.at) / 1000;
      if (ran < 20) return;
      if (this.catching.behind - this.behind < ran * (CATCH_UP - 1) * 0.4) this.speedWorks = false;
      this.catching = { at: now, behind: this.behind };
    }

    jump(now, player, amount) {
      const forward = this.behind > 0;
      const left = forward ? this.behind - amount : 0;
      this.seekTo(player, this.expected(now) - left, this.behind, left);
      this.restart(now);
      this.applyRate(now, player, left > TRIM_LIMIT ? CATCH_UP : 1);
      this.message = (forward ? 'Skipped ahead ' : 'Went back ') + words(amount) + '.';
    }

    applyRate(now, player, rate) {
      if (rate === this.rate && now - this.rateSetAt < 5000) return;
      if (rate !== this.rate) this.samples = [];
      player.setRate(rate);
      this.rate = rate;
      this.rateSetAt = now;
    }

    pausedMessage(toScene) {
      if (this.behind < TRIM_LIMIT) return 'Paused.';
      const can = this.speedWorks ? recoverable(toScene) : 0;
      const plan = this.behind <= can || !this.seekWorks ? 'Will speed up to catch up.'
        : 'Will skip ' + words(this.behind - this.keep(can)) + ' when you press play.';
      return 'Paused, ' + words(this.behind) + ' behind. ' + plan;
    }
  }

  root.MidnightEngine = { Engine, parseTime, formatTime, words, recoverable, QUIET_ZONE };
  if (typeof module !== 'undefined') module.exports = root.MidnightEngine;
})(globalThis);
