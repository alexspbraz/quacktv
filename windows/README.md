<div align="center">

<img src=".github/images/icon.png" width="128" alt="QuackTV icon: a duck on a little TV">

# QuackTV

An IPTV player with a TV guide, for Windows and Android. You bring the playlist.

[![Latest release](https://img.shields.io/github/v/release/alexspbraz/quacktv?label=download&color=2563C9)](https://github.com/alexspbraz/quacktv/releases/latest)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-2563C9)
[![Desktop: MIT license](https://img.shields.io/badge/desktop-MIT-FFD23F)](LICENSE)
[![Android: GPL-3.0 license](https://img.shields.io/badge/android-GPL--3.0-FFD23F)](android/LICENSE)

<img src=".github/images/main.png" width="900" alt="QuackTV main window with channel groups, a channel list showing programme progress, video and programme details">

</div>

QuackTV is free, needs no account and sends no telemetry. The [Android and Android TV app](#android-and-android-tv) is in this repository too. The rest of this page is about Windows, where it is a native app that uses about 85 MB of memory while idle, opens in about a second and copes with playlists of 50,000 channels.

## What it does

| | |
|---|---|
| Playlists | M3U and M3U8 from a web address or a file, several at once, automatic refresh |
| Organising | Live TV, VOD and radio in separate tabs, categories you can rename, move or hide, search, favourites, recently watched |
| TV guide | XMLTV (plain or `.gz`), what's on now and next, a timeline, programme search, automatic channel matching you can correct |
| Playback | HLS, MPEG-TS, UDP and video files, H.264, HEVC, AV1 and more on your graphics card, audio tracks, subtitles, automatic reconnect, seek and resume for films |
| Window | fullscreen, mini player, keep on top, channel up/down and number keys, dark and light themes |
| Languages | English and Portuguese (Portugal) |

Playback uses [mpv](https://mpv.io) and FFmpeg. RTP, RTSP and RTMP addresses are accepted, but I haven't tested them.

<div align="center">
<img src=".github/images/guide.png" width="900" alt="Timeline TV guide showing programmes for several channels">

<sub>Screenshots use made-up channels and programmes.</sub>
</div>

## Install

Download one of these from [Releases](https://github.com/alexspbraz/quacktv/releases/latest). Both include everything they need.

| File | Choose it if |
|---|---|
| `QuackTV-x.y.z-setup.exe` | you want it installed, with a Start menu shortcut (no administrator rights needed) |
| `QuackTV-x.y.z-win-x64.zip` | you want a portable copy that runs from any folder |

With the installer:

1. Run `QuackTV-x.y.z-setup.exe`.
2. Open QuackTV from the Start menu.

With the zip:

1. Right-click it, choose **Extract All**, and pick a folder you can write to (not `Program Files`).
2. Run `QuackTV.exe`. Your settings and playlists are kept in the `data` folder beside it.

Windows may say "Windows protected your PC" because QuackTV is not code-signed. If you got the file from this page, choose **More info**, then **Run anyway**. To check it first, compare this with `SHA256SUMS.txt` from the release:

```powershell
Get-FileHash .\QuackTV-x.y.z-setup.exe
```

## First steps

1. Click **+** and paste your M3U playlist address, or choose a file.
2. For a TV guide, paste its XMLTV address into **Programme guide**. Left empty, QuackTV uses the one your playlist names, if it can read it.
3. Double-click a channel.

Right-click a channel to favourite it, hide it, move it or fix its guide match. Press **Ctrl+G** for the TV guide.

The tabs above the categories separate **Live TV**, **VOD**, **Radio** and **All**. VOD and Radio appear only if the playlist has some. In **Edit categories** you can untick what you don't want to see, rename categories (two with the same name merge) and move them between tabs. Your changes stay after a playlist refresh. QuackTV guesses the type from the playlist, so move anything it gets wrong.

<details>
<summary>Keyboard and mouse</summary>

Main window, when not typing in a box:

| Key | Action |
|---|---|
| Space | Play or pause |
| S | Stop |
| M | Mute |
| + / - | Volume |
| Left / Right | Back or forward 10 seconds (films and files) |
| Home | Start the film again (when not in a list) |
| Up / Down | Previous or next channel (inside a list they move the selection) |
| Page Up / Page Down | Previous or next channel |
| 0-9 | Go to a channel number: the playlist's number, otherwise the position in the list |
| F, F11 | Fullscreen |
| Ctrl+M | Mini player |
| Ctrl+T | Keep the window on top, on or off |
| Esc | Leave fullscreen or the mini player |
| Ctrl+O | Open a file or playlist |
| Ctrl+F | Search channels |
| Ctrl+G | TV guide |
| Ctrl+, | Settings |
| Ctrl+D | Favourite the selected channel |
| Enter | Play the selected channel, first search result or typed address |

On the video, double-click for fullscreen and use the wheel for volume.

TV guide window:

| Key | Action |
|---|---|
| Left / Right | Previous or next programme |
| Up / Down | Previous or next channel |
| Shift+wheel | Move through time |
| Home | Back to now |
| Enter | Play the channel, or open the search result |
| Ctrl+F | Search programmes |
| Esc | Clear the search, or close |

</details>

## Limits

- QuackTV comes with no channels or content. Use playlists and streams you have the right to watch.
- DRM-protected channels don't play. They show a lock.
- `.xz` guides can't be read. Use `.gz` or plain XML.
- A live stream that fails or goes silent for 15 seconds is reconnected up to five times.
- Seeking and speed control work for films, episodes and local files, not live channels.
- In the author's tests, memory during 1080p playback was about 310 to 330 MB.

## Privacy

QuackTV connects to the addresses in your playlists and guides, including the logo addresses they contain. You can turn logos off in Settings.

Data is stored in `%LOCALAPPDATA%\QuackTV`, or in `data\` beside the program for the portable zip. Playlist and guide addresses are encrypted for your Windows account. Individual stream addresses are not encrypted, and with many providers they contain your password, so treat the database file as private. Resume positions are saved against a fingerprint of the address.

Logs are kept for a week. They shorten every address to the server name and file type.

Playlists are treated as untrusted. A playlist from the web can only point at network streams, no playlist can point at a network share, and the only request headers taken from a playlist are User-Agent, Referer, Origin and Cookie.

More: [configuration](docs/CONFIGURATION.md), [troubleshooting](docs/TROUBLESHOOTING.md), [third-party notices](THIRD-PARTY-NOTICES.md).

## Android and Android TV

A separate app for phones, tablets, Android TV and Google TV lives in [`android/`](android). There is no download for it yet, so you [build it yourself](android/docs/BUILD.md). Its [README](android/README.md) lists what it does, and [compatibility](android/docs/COMPATIBILITY.md) says what has been tested.

## Translations

Adding a language takes one file and no programming. Windows and Android each have their own file: see [translating the Windows app](docs/TRANSLATING.md) or [translating the Android app](android/TRANSLATING.md).

## Build from source

You need Windows 10 or 11 (x64) and the .NET 10 SDK. Visual Studio is not required.

```powershell
git clone https://github.com/alexspbraz/quacktv
cd quacktv
.\tools\fetch-libmpv.ps1      # once: downloads and checks the playback engine
dotnet test
dotnet run --project src\QuackTV.App -c Release
.\build\publish.ps1           # portable zip, and the installer if Inno Setup 6 is installed
```

`.\tools\test-streams.ps1` serves local test streams (needs ffmpeg and Python), and `python tools\gen-testdata.py` writes test playlists, including one with 50,000 channels. `QuackTV.exe <address>` opens a file, playlist or stream on start.

## License

The Windows app is under the [MIT License](LICENSE). The Android app in `android/` is under [GPL-3.0](android/LICENSE), because the FFmpeg decoders it uses are GPL. The playback engine (libmpv with FFmpeg) is LGPL and ships as a separate `libmpv-2.dll` that you can replace. See [third-party notices](THIRD-PARTY-NOTICES.md).
