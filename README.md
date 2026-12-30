# Midnight Sync

Pick a movie and a scene. The app starts the movie in VLC at the right second, so that the scene lands exactly at midnight on New Year's Eve (or at any other time you choose).

## What you need
- Windows 10 or 11
- [VLC](https://www.videolan.org/) 3, installed the normal way
- The movie as a file on your PC. Streaming services won't work.

## How to use it
1. Download `MidnightSync.zip` from [Releases](../../releases/latest), unzip it, open `MidnightSync.exe` and pick the movie.
2. Set the scene time. Type it (`2:22:38.95`), or click **Open in VLC**, pause on the exact moment and click **Use current moment**.
3. Click **Rehearse** to try it. It jumps to 2 minutes before the scene and counts down.
4. On the night, click **Arm**, plug the PC in and leave the lid open. The movie starts by itself.

Armed late? It joins the movie at the right spot.

## Pausing
Pause in VLC whenever you like. When you press play, the movie runs at 1.1x until it has caught up: a 5-minute break takes about 50 minutes. If there isn't enough time left, it skips only what it can't win back. Real catching up stops 2 minutes before the scene; after that, only tiny speed changes (3%) or a jump after a pause are used.

**Sync off** hands VLC back to you.

## Screen delay
If your TV or Bluetooth speaker runs late, enter the delay in milliseconds and the movie runs that much early.

## Is it safe?
You don't have to take anyone's word for it.

**What it does on your PC**

| It does | Why | Code |
|---|---|---|
| Asks an internet time server for the time | PC clocks are often off. Nothing about you or your movie is sent. | [Support.cs](src/Support.cs) |
| Opens VLC and controls it through VLC's own web interface | To start, pause and seek. It only accepts connections from your own PC, and uses a new random password each time. | [Vlc.cs](src/Vlc.cs) |
| Keeps the PC awake while armed | So the movie starts. Your power settings aren't changed. | [Support.cs](src/Support.cs) |
| Saves your choices in `%APPDATA%\MidnightSync` | So you don't have to enter them twice. | [Support.cs](src/Support.cs) |

**What it doesn't do:** ask for admin rights, install anything, start with Windows, update itself, track you, or change or upload your movie. To remove it, delete the app and the folder above.

**How to check**
- **Read it.** It's a few short C# files in [src](src), with no third-party libraries.
- **Check where the download came from.** The app in [Releases](../../releases) is built by GitHub from this code, not on someone's PC. With [GitHub CLI](https://cli.github.com/), run `gh attestation verify MidnightSync.exe --repo ethicergy/midnight-sync`.
- **Build it yourself.** Download the code and run `build.cmd`. It uses the compiler included in Windows.

**Windows may still say "unknown publisher".** That means the app has no paid signing certificate, not that something was found in it. If you're happy with the checks above, click **More info**, then **Run anyway**.

## Known limits
- It can't stop a closed lid, an empty battery or a Windows Update restart. After a restart, open it and click Arm again.
- For this VLC window, sound is decoded on the PC instead of being sent raw (DTS/Dolby) to a receiver, because raw sound can't be sped up.

## Licence
[MIT](LICENSE). Use it, change it, share it.
