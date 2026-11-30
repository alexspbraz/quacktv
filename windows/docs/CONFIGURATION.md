# Configuration (Windows)

## Where data is stored

| How you run QuackTV | Folder |
|---|---|
| Installed, or from source | `%LOCALAPPDATA%\QuackTV` |
| From the portable zip, or with a `portable.txt` beside `QuackTV.exe` | `data\` beside the program |
| With the `QUACKTV_DATA` environment variable set | the folder it names (this wins over both) |

| File | Contents |
|---|---|
| `quacktv.db` | playlists, channels, your category changes, favourites, hidden items, history, resume positions, programme guide |
| `settings.json` | everything in the Settings window, window position, volume |
| `logs\` | one file a day, kept for 7 days |
| `logos\` | cached channel logos |
| `temp\` | downloads in progress |

To move or back up your library, close QuackTV and copy the whole folder. Playlist and guide addresses are encrypted for your Windows account, so on another PC or account you have to enter them again (edit each playlist). Stream addresses inside the database are not encrypted.

## Per playlist (the edit button)

| Setting | Meaning |
|---|---|
| M3U address or file / Xtream login | which of the two the playlist is |
| Address or file | M3U: an `http` or `https` address, or a local file |
| Server, Username, Password | Xtream: the provider's address (`host:port` is enough) and your account; the guide comes from the same server unless you give one |
| Automatic refresh | never, or every 6, 12 or 24 hours |
| Guide addresses or files | up to five XMLTV addresses or files, one a line, plain, `.gz` or `.xz`; for a channel in more than one, the first wins; empty uses the ones the playlist names |
| Guide update | only when asked, or every 6, 12 or 24 hours |

## settings.json

Edit it only while QuackTV is closed. If the file is damaged, QuackTV starts with the defaults.

| Key | Values (default first) |
|---|---|
| `Language` | `System`, `en`, or a translation's code such as `pt-PT` |
| `Theme` | `Dark`, `Light`, `System` |
| `Hwdec` | `auto-safe`, `d3d11va`, `nvdec`, `d3d11va-copy`, `auto-copy`, `no` |
| `Adapter` | `""`, or the start of a graphics card's name |
| `AudioDevice` | `""`, or an mpv audio device name |
| `AudioLanguage`, `SubtitleLanguage` | `""`, or codes such as `por,pt,eng` |
| `SubtitlesOff` | `false` |
| `BufferSeconds` | `0` (automatic), `2`, `5`, `10` |
| `ShowLogos` | `true` |
| `SubtitlePercent` | `100`, from `50` to `300` |
| `AutoReconnect` | `true` |
| `SortByName` | `false` |
| `GuideOffsetHours` | `0`, from `-12` to `12` |
| `PlayLastOnStart`, `StartFullscreen`, `AlwaysOnTop` | `false` |
| `CheckForUpdates` | `false`; `true` asks GitHub at start, at most once a day |
| `LastUpdateCheck` | written by the app |
| `Volume`, `Muted` | `100`, `false` |
| `WindowLeft`, `WindowTop`, `WindowWidth`, `WindowHeight`, `Maximized`, `LibraryWidth` | written when you close the app |

## What a playlist can set

For each channel: `User-Agent`, `Referer`, `Origin` and `Cookie`, from `#EXTVLCOPT`, `#EXTHTTP` or `address|User-Agent=...`. Everything else in `#EXTVLCOPT` is ignored. `#KODIPROP` is only read to tell whether a channel is DRM-protected.

A playlist from the web can only name network streams. A local playlist file can also name files on a local drive. No playlist can name a network share.

## Command line

`QuackTV.exe <file, playlist or stream address>`
