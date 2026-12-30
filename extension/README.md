# Midnight Sync for browsers (early version)

The same idea as the Windows app, for movies you stream: pick a scene, and the movie in your tab starts by itself so that the scene lands exactly at midnight. If you pause, it speeds up to catch up.

For Edge, Chrome, Brave and other Chromium browsers.

## Try it
1. Download this branch: **Code > Download ZIP**, then unzip it.
2. Open `edge://extensions` (or `chrome://extensions`, `brave://extensions`) and turn on **Developer mode**.
3. Click **Load unpacked** and pick this `extension` folder.
4. Open your movie, start it, then click the Midnight Sync icon.
5. Pause on the exact moment and click **Use current moment**, or type the scene time.
6. Click **Rehearse** to try it: it jumps to 2 minutes before the scene.
7. On the night, open the movie, click on the page once, and click **Arm**. Keep the tab in front.

Arm it within half an hour or so of the start. Streaming sites may sign out or close a movie that has been paused for hours.

## Which sites work?

| Site | Status |
|---|---|
| YouTube | Tested: start, pause and catch-up, without ads |
| Netflix | Written for, not tested yet. Skipping goes through Netflix's own player. |
| Prime Video | Written for, not tested yet |
| JioHotstar, Disney+, Max, Hulu, Apple TV, SonyLIV, ZEE5 | General support only, not tested yet |
| Other sites with a normal video player | Should work if the video isn't embedded from another site |

**Tried one? Please [open an issue](../../../issues)** and say what worked, what didn't, and which site and browser you used.

## Good to know
- **Ads:** it waits for an ad to finish, then catches up. An ad at the big moment can't be fixed, so use an ad-free plan if it matters.
- **Scene times differ between sites,** because of intros and different cuts. Set the time on the site you'll use.
- **If a site doesn't allow skipping,** it catches up with speed alone, up to 1.25x, or tells you where to drag the slider.
- **Terms:** some streaming services restrict tools that control their player. Check the rules of the ones you use.

## Is it safe?
- **It can only touch a tab after you click its icon there.** It doesn't ask for access to all your sites.
- It uses the normal player controls: play, pause, position and speed. It doesn't download video, get around copy protection, or block or skip ads.
- The only outside request is to Akamai's public time service (`time.akamai.com`), because PC clocks are often off. Nothing about you or your movie is sent.
- Your scene times are saved in your browser only.

| Permission | Why |
|---|---|
| `activeTab`, `scripting` | Control the player in the tab where you click the icon |
| `storage` | Remember your scene times |
| `alarms` | Keep the countdown running |
| `power` | Keep the PC awake while armed |

## Tests
Run `node extension/tests/engine.test.js`, or open `tests/engine.test.html` in a browser.
