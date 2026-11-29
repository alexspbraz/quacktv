<div align="center">

<img src=".github/images/icon.png" width="128" alt="QuackTV icon: a duck on a little TV">

# QuackTV

**A light, fast IPTV player for Windows, with a real TV guide.**

[![Latest release](https://img.shields.io/github/v/release/alexspbraz/quacktv?label=download&color=2563C9)](https://github.com/alexspbraz/quacktv/releases/latest)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-2563C9)
[![MIT license](https://img.shields.io/badge/license-MIT-FFD23F)](LICENSE)

No account. No subscription. No telemetry. You bring the playlist, QuackTV plays it.

<img src=".github/images/main.png" width="900" alt="QuackTV main window with channel groups, a channel list showing programme progress, video and programme details">

</div>

## Why QuackTV

- **Light.** A native Windows app, not a web page in a box. About 85 MB of memory when idle and no measurable CPU.
- **Quick.** Opens in about a second. Imports 50,000 channels in a few seconds and stays responsive.
- **Plays a lot.** Built on [mpv](https://mpv.io) and FFmpeg: HLS, MPEG-TS, UDP and ordinary video files, with H.264, HEVC, AV1 and more, decoded on your graphics card. RTP, RTSP and RTMP are supported by the engine.
- **A proper TV guide.** XMLTV guides (plain or `.gz`), now and next on every channel, a timeline, and programme search.
- **Private.** Everything stays on your PC. Passwords are stripped from logs.

<div align="center">
<img src=".github/images/guide.png" width="900" alt="Timeline TV guide showing programmes for several channels">

<sub>Screenshots use made-up channels and programmes.</sub>
</div>

## Install

Get the latest files from **[Releases](https://github.com/alexspbraz/quacktv/releases/latest)** and pick one:

| Download | Best for | Needs |
|---|---|---|
| **`QuackTV-x.y.z-setup.exe`** | Most people: Start-menu shortcut and uninstaller, no administrator rights | [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **`QuackTV-x.y.z-win-x64-standalone.zip`** | "Just make it work": portable, with .NET included | nothing |
| **`QuackTV-x.y.z-win-x64.zip`** | The smallest portable copy | [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) |

**Using the installer**

1. If you don't have it yet, install the **.NET 10 Desktop Runtime (x64)** from the link above.
2. Run `QuackTV-x.y.z-setup.exe` and follow the steps.
3. Start **QuackTV** from the Start menu.

**Using a portable zip**

1. Right-click the zip, choose **Extract All**, and pick a folder you can write to (not `Program Files`).
2. Run `QuackTV.exe` from that folder. Your settings and playlists stay in the `data` folder next to it.

> **Windows may say "Windows protected your PC".** QuackTV is not code-signed. If you downloaded it from this page, choose **More info → Run anyway**. To check a download first, compare its fingerprint with `SHA256SUMS.txt` on the release page:
> ```powershell
> Get-FileHash .\QuackTV-x.y.z-setup.exe
> ```

## Get started in a minute

**Em português:** abra **Definições** (a roda dentada), escolha **Português (Portugal)** em *Language / Idioma* e volte a abrir o QuackTV.

1. Click **+** and paste your M3U playlist address, or choose a file.
2. For a TV guide, paste its XMLTV address into **Programme guide**. Leave it empty to use the one your playlist advertises.
3. Double-click a channel. That's it.

Right-click a channel to favourite, hide or move it, or to correct its guide match. Press **Ctrl+G** for the TV guide.

**Categories:** switch between **Live TV**, **VOD**, **Radio** and **All** above the category list (VOD and Radio appear only when the playlist has any). **Edit categories** shows or hides several at once, renames them (two with the same name merge) and moves them between Live TV, VOD and Radio. Your changes survive playlist refreshes. The type is detected from the playlist's marks and addresses, so move anything it gets wrong.

## What's inside

| | |
|---|---|
| **Playlists** | several at once, Live TV, VOD and radio apart, editable categories, search, favourites, recently watched, hide what you don't want, automatic refresh |
| **Guide** | automatic channel matching, manual correction, timeline, search, local time zone, automatic updates |
| **Playback** | seek bar and resume for films and episodes, audio tracks, subtitles (also from a file), picture shape, hardware decoding, automatic reconnect, network buffer |
| **Window** | fullscreen, mini player, keep on top, channel up/down and number keys, dark and light themes, English and Portuguese (Portugal) |

<details>
<summary><b>Keyboard and mouse</b></summary>

Main window, when not typing in a box:

| Key | Action |
|---|---|
| Space | Play / pause |
| S | Stop |
| M | Mute |
| + / - | Volume |
| Left / Right | Skip 10 seconds back / forward (films and files) |
| Home | Start the film again (when not in a list) |
| Up / Down | Previous / next channel (inside a list they move the selection) |
| Page Up / Page Down | Previous / next channel |
| 0-9 | Go to a channel number: the playlist's number, else the position in the list |
| F, F11 | Fullscreen |
| Ctrl+M | Mini player |
| Ctrl+T | Keep the window on top (on/off) |
| Esc | Leave fullscreen or the mini player |
| Ctrl+O | Open file or playlist |
| Ctrl+F | Search channels |
| Ctrl+G | TV guide |
| Ctrl+, | Settings |
| Ctrl+D | Favourite the selected channel |
| Enter | Play the selected channel, first search result or typed address |

Mouse on the video: double-click for fullscreen, wheel for volume.

TV guide window:

| Key | Action |
|---|---|
| Left / Right | Previous / next programme |
| Up / Down | Previous / next channel |
| Shift+wheel | Move through time |
| Home | Back to now |
| Enter | Play the channel, or open the search result |
| Ctrl+F | Search programmes |
| Esc | Clear the search, or close |

</details>

## Good to know

- QuackTV **comes with no channels or content**. Use playlists and streams you have the right to watch.
- DRM-protected channels do not play. They are marked with a lock.
- Guides compressed as `.xz` are not supported; use `.gz` or plain XML.
- A live stream that errors or goes silent for 15 seconds is reconnected up to five times.
- The seek bar and speed control are for films, episodes and local files, not live channels. A film you leave part-way continues from there next time.

## Your data and privacy

QuackTV connects to the addresses in your playlists and guides, including the channel logos they name (logos can be turned off in Settings). It sends no telemetry.

Data lives in `%LOCALAPPDATA%\QuackTV`, or in `data\` next to the program for the portable zips. Playlist and guide addresses are encrypted for your Windows account. **Individual stream addresses are not**, and with many providers they contain your password, so treat the database file as private.

Resume positions are stored under a fingerprint of the address, not the address.

Logs keep only the host and file type of each address, for one week.

Playlists are treated as untrusted: only network streams are accepted from remote playlists, no playlist can point at a network share, and only the User-Agent, Referer, Origin and Cookie request headers are honoured.

More: [configuration](docs/CONFIGURATION.md) · [troubleshooting](docs/TROUBLESHOOTING.md) · [third-party notices](THIRD-PARTY-NOTICES.md)

## Help translate

QuackTV speaks English and Portuguese (Portugal). Adding another language is one file and no programming: see [Translating QuackTV](docs/TRANSLATING.md).

## Build from source

Needs Windows 10/11 x64 and the .NET 10 SDK. Visual Studio is not required.

```powershell
git clone https://github.com/alexspbraz/quacktv
cd quacktv
.\tools\fetch-libmpv.ps1      # once: downloads and verifies the playback engine
dotnet test
dotnet run --project src\QuackTV.App -c Release
.\build\publish.ps1           # release zips, plus the installer if Inno Setup 6 is installed
```

Local test streams (needs ffmpeg and Python): `.\tools\test-streams.ps1`. Test playlists, including one with 50,000 channels: `python tools\gen-testdata.py`. `QuackTV.exe <address>` opens a file, playlist or stream on start.

## License

QuackTV is released under the [MIT License](LICENSE). The playback engine (libmpv with FFmpeg) is LGPL and ships as a separate, replaceable `libmpv-2.dll`; see [third-party notices](THIRD-PARTY-NOTICES.md).
