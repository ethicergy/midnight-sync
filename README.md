# Midnight Sync

Pick a movie and a scene. The app starts the movie in your media player at the right second, so that the scene lands exactly at midnight on New Year's Eve (or at any other time you choose).

## What you need
- Windows 10 or 11
- One of these players: **VLC 3, mpv, mpv.net, MPC-HC, MPC-BE or PotPlayer**
- The movie as a file on your PC. Streaming services won't work.

## How to use it
1. Download `MidnightSync.zip` from [Releases](../../releases/latest), unzip it, open `MidnightSync.exe` and pick the movie.
2. Set the scene time. Type it (`2:22:38.95`), or click **Open in player**, pause on the exact moment and click **Use current moment**.
3. Click **Rehearse** to try it. It jumps to 2 minutes before the scene and counts down.
4. On the night, click **Arm**, plug the PC in and leave the lid open. The movie starts by itself.

Armed late? It joins the movie at the right spot.

## Players
The app lists the players it finds. If yours is missing, choose **Another copy or folder...** and pick its program file; portable copies work too.

| Player | Tested version | How it's controlled |
|---|---|---|
| VLC | 3.0.21 | VLC's own web interface, from your PC only |
| mpv, mpv.net | December 2026 build, 7.1.2 | mpv's official control channel |
| MPC-HC, MPC-BE | 2.8.7, 1.9.4 | Their official remote API |
| PotPlayer | 26.10.21 | Its window messages, which aren't officially documented |

- **First time with a player?** Open it once by itself and answer any welcome questions. They would block the movie from loading.
- **PotPlayer** changes speed with its Z, X and C keys, so leave those at their defaults. It may play a moment of the movie when you click Arm, before it is paused.
- **Not supported:** Windows Media Player, the Windows 11 Media Player, KMPlayer and GOM Player.

## Pausing
Pause in the player whenever you like. When you press play, the movie runs at 1.1x until it has caught up: a 5-minute break takes about 50 minutes. If there isn't enough time left, it skips only what it can't win back. Real catching up stops 2 minutes before the scene; after that, only tiny speed changes (3%) or a jump after a pause are used.

**Sync off** hands the player back to you.

## Screen delay
If your TV or Bluetooth speaker runs late, enter the delay in milliseconds and the movie runs that much early.

## Is it safe?
You don't have to take anyone's word for it.

**What it does on your PC**

| It does | Why | Code |
|---|---|---|
| Asks an internet time server for the time | PC clocks are often off. Nothing about you or your movie is sent. | [Support.cs](src/Support.cs) |
| Opens your player and controls it | To start, pause, seek and change speed. VLC's web interface only accepts connections from your own PC, with a new random password each time. | [Vlc.cs](src/Vlc.cs), [Mpv.cs](src/Mpv.cs), [Mpc.cs](src/Mpc.cs), [PotPlayer.cs](src/PotPlayer.cs) |
| Looks for installed players | To fill the player list. It checks the usual folders and Windows' list of programs. | [Players.cs](src/Players.cs) |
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
- In VLC and mpv, sound is decoded on the PC instead of being sent raw (DTS/Dolby) to a receiver, because raw sound can't be sped up. In the other players, turn that off yourself if you use it.

## Licence
[MIT](LICENSE). Use it, change it, share it.
