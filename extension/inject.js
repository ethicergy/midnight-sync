// Puts the extension's own files into the movie's tab. Used by the popup and after a page reload.
'use strict';
async function inject(tabId, url) {
  if (/(^|\.)netflix\.com$/.test(new URL(url).hostname)) {
    await chrome.scripting.executeScript({ target: { tabId }, files: ['netflix-page.js'], world: 'MAIN' });
  }
  await chrome.scripting.executeScript({ target: { tabId }, files: ['engine.js', 'content.js'] });
}
