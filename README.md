# QuackTV

Lightweight Windows IPTV player (C# / .NET 10 / WPF, playback by libmpv). Plays only streams and files you provide.

## Install

Download one of these from [Releases](https://github.com/alexspbraz/quacktv/releases) (or build them with `build\publish.ps1`). The program is not code-signed, so Windows SmartScreen may warn; compare the file with `SHA256SUMS.txt`.

- `QuackTV-x.y.z-win-x64.zip`: extract and run `QuackTV.exe`. Needs the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0).
- `QuackTV-x.y.z-win-x64-standalone.zip`: the same with .NET included.
- `QuackTV-x.y.z-setup.exe`: per-user installer (needs the runtime).

More: [configuration](docs/CONFIGURATION.md), [troubleshooting](docs/TROUBLESHOOTING.md), [third-party notices](THIRD-PARTY-NOTICES.md).

## Build from source

Needs Windows 10/11 x64 and the .NET 10 SDK. No Visual Studio.

```powershell
.\tools\fetch-libmpv.ps1                      # once: downloads and verifies libmpv-2.dll into native\
dotnet test                                   # run after fetch-libmpv
dotnet run --project src\QuackTV.App -c Release
.\build\publish.ps1                           # release zips (and installer if Inno Setup 6 is installed)
```

An optional argument opens a file, playlist or stream address on start: `QuackTV.exe udp://127.0.0.1:12345`.

Local test streams (needs ffmpeg and python): `.\tools\test-streams.ps1`. Test playlists, including one with 50,000 channels: `python tools\gen-testdata.py`.

## Playlists

Add an M3U / M3U8 playlist from an http(s) address or a file with the **+** button (or open the file with Ctrl+O). Right-click a channel to favourite or hide it, and right-click a group to hide the group. Playlists can refresh automatically.

Playlist content is treated as untrusted: only network stream addresses are accepted from remote playlists, playlists can never point at network shares, and only the User-Agent, Referer, Origin and Cookie request headers are honoured.

## Programme guide

Enter an XMLTV address or file (plain or `.gz`) in the playlist's settings, or leave it empty to use the one the playlist advertises. `.xz` guides are not supported. Channels are matched by `tvg-id`, then by name; right-click a channel and choose **Choose guide channel** to correct one. Yesterday to a week ahead is kept, times are shown in your local time zone, and an unchanged guide is not downloaded again.

**TV guide** (button in the sidebar, or Ctrl+G) shows a timeline for the listed channels: arrows move between programmes and channels, Shift+wheel moves through time, Home returns to now, Enter plays, and Ctrl+F searches upcoming programme titles.

DRM-protected channels in a playlist will not play.

## Your data

Stored in `%LOCALAPPDATA%\QuackTV`. Put an empty `portable.txt` beside the program to keep it in `data\` there instead (`QUACKTV_DATA` overrides both). Nothing is sent anywhere except the requests for your own playlists, guides, streams and channel logos. Logos are loaded from whatever web server the playlist names and cached in `logos\\`.

Playlist and guide addresses are encrypted for your Windows account (DPAPI). **Individual stream addresses are not**, and with many providers they contain your account password, so treat the database file as sensitive.

## Playback

The gear button has audio track, subtitles (including loading a file), picture shape, speed (films and local files only; not live channels) and network buffer. A live stream that errors, ends or stays silent for 15 seconds is reconnected up to five times. Volume, mute, buffer choice and window position are remembered in `settings.json`.

## Settings

The gear in the sidebar (Ctrl+,): hardware decoding, graphics card, audio output, network buffer, preferred audio and subtitle languages, dark or light theme (applied at the next start), logos, start-up behaviour, and data and log folders. Changing a playback setting restarts the player and resumes the channel.

## Logs

One file a day in `logs\` inside the data folder, kept for a week. Account passwords can sit anywhere in an IPTV address, so logs keep only the scheme, host and file type of every address. **Copy diagnostics** in Settings puts version, graphics and decoder facts on the clipboard.

## Keys

Main window, when not typing in a box:

| Key | Action |
|---|---|
| Space | Play / pause |
| S | Stop |
| M | Mute |
| + / - | Volume |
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

## License

QuackTV is released under the [MIT License](LICENSE). The playback engine (libmpv with FFmpeg) is LGPL and ships as a separate, replaceable `libmpv-2.dll`; see [third-party notices](THIRD-PARTY-NOTICES.md).
