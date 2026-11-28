# QuackTV

Lightweight Windows IPTV player (C# / .NET 10 / WPF, playback by libmpv). Plays only streams and files you provide.

**Status: in development.** Playback and playlists work. The programme guide (EPG), settings and installer are not built yet.

## Build and run

Needs Windows 10/11 x64 and the .NET 10 SDK. No Visual Studio.

```powershell
.\tools\fetch-libmpv.ps1                      # once: downloads and verifies libmpv-2.dll into native\
dotnet test                                   # run after fetch-libmpv
dotnet run --project src\QuackTV.App -c Release
```

An optional argument opens a file, playlist or stream address on start: `QuackTV.exe udp://127.0.0.1:12345`.

Local test streams (needs ffmpeg and python): `.\tools\test-streams.ps1`. Test playlists, including one with 50,000 channels: `python tools\gen-testdata.py`.

## Playlists

Add an M3U / M3U8 playlist from an http(s) address or a file with the **+** button (or open the file with Ctrl+O). Right-click a channel to favourite or hide it, and right-click a group to hide the group. Playlists can refresh automatically.

Playlist content is treated as untrusted: only network stream addresses are accepted from remote playlists, playlists can never point at network shares, and only the User-Agent, Referer, Origin and Cookie request headers are honoured.

## Your data

Stored in `%LOCALAPPDATA%\QuackTV`. Put an empty `portable.txt` beside the program to keep it in `data\` there instead (`QUACKTV_DATA` overrides both). Nothing is sent anywhere except the requests for your own playlists and streams.

Playlist and guide addresses are encrypted for your Windows account (DPAPI). **Individual stream addresses are not**, and with many providers they contain your account password, so treat the database file as sensitive.

## Keys

| Key | Action |
|---|---|
| Space | Play / pause |
| S | Stop |
| M | Mute |
| + / - | Volume |
| F, F11 | Fullscreen (Esc leaves) |
| Ctrl+O | Open file or playlist |
| Ctrl+F | Search channels |
| Ctrl+D | Favourite the selected channel |
| Enter | Play the selected channel, first search result or typed address |

Fullscreen only: double-click leaves, mouse wheel changes volume.
