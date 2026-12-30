// Netflix only. Moving its video directly makes Netflix show an error, so this asks Netflix's own player to seek.
// It runs in the page itself because that player isn't visible to extensions. It reads and sends nothing.
(function () {
  'use strict';
  if (window.midnightSyncNetflix) return;
  window.midnightSyncNetflix = true;
  document.addEventListener('midnight-sync-seek', event => {
    const ms = Number(event.detail);
    if (!Number.isFinite(ms) || ms < 0) return;
    try {
      const players = window.netflix.appContext.state.playerApp.getAPI().videoPlayer;
      const ids = players.getAllPlayerSessionIds();
      const id = ids.find(x => String(x).startsWith('watch')) || ids[0];
      players.getVideoPlayerBySessionId(id).seek(ms);
    } catch (e) {
      console.warn("Midnight Sync: Netflix's player has changed, so skipping doesn't work.", e);
    }
  });
})();
