# Configuration

## Where data lives

| Situation | Folder |
|---|---|
| Installed, or run from source | `%LOCALAPPDATA%\QuackTV` |
| A `portable.txt` beside `QuackTV.exe` (the zip downloads) | `data\` beside the program |
| Environment variable `QUACKTV_DATA` set | that folder (overrides both) |

| File | Contents |
|---|---|
| `quacktv.db` | playlists, channels, favourites, hidden items, history, programme guide |
| `settings.json` | everything in the Settings window, window position, volume |
| `logs\` | one file a day, kept 7 days |
| `logos\` | cached channel logos |
| `temp\` | downloads in progress |

To move or back up a library, copy the whole folder while QuackTV is closed. Playlist and guide addresses are encrypted for your Windows account, so after moving to another PC or account you have to enter them again (edit each playlist). Stream addresses inside the database are **not** encrypted.

## Per playlist (the edit button)

| Setting | Meaning |
|---|---|
| Address or file | an `http(s)` M3U address or a local file |
| Automatic refresh | never, 6, 12 or 24 hours |
| Programme guide | XMLTV address or file, plain or `.gz`; empty uses the one the playlist advertises |
| Guide update | only when asked, 6, 12 or 24 hours |

## settings.json

Edit only while QuackTV is closed. A damaged file is replaced by the defaults.

| Key | Values (default first) |
|---|---|
| `Language` | `System`, `en`, `pt-PT` |
| `Theme` | `Dark`, `Light`, `System` |
| `Hwdec` | `auto-safe`, `d3d11va`, `nvdec`, `d3d11va-copy`, `auto-copy`, `no` |
| `Adapter` | `""` or the start of a graphics card's name |
| `AudioDevice` | `""` or an mpv audio device name |
| `AudioLanguage`, `SubtitleLanguage` | `""` or codes such as `por,pt,eng` |
| `SubtitlesOff` | `false` |
| `BufferSeconds` | `0` (automatic), `2`, `5`, `10` |
| `ShowLogos` | `true` |
| `PlayLastOnStart`, `StartFullscreen`, `AlwaysOnTop` | `false` |
| `Volume`, `Muted` | `100`, `false` |
| `WindowLeft`, `WindowTop`, `WindowWidth`, `WindowHeight`, `Maximized`, `LibraryWidth` | written on exit |

## What playlists may set

Per channel: `User-Agent`, `Referer`, `Origin`, `Cookie` (from `#EXTVLCOPT`, `#EXTHTTP` or `address|User-Agent=...`). Everything else in `#EXTVLCOPT` and `#KODIPROP` is ignored. Remote playlists can only name network streams; a local playlist file may also name files on a local drive. No playlist can name a network share.

## Command line

`QuackTV.exe <file, playlist or stream address>`
