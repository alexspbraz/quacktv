# QuackTV for Android

An IPTV player for Android phones, tablets, Android TV and Google TV. It plays **your own** M3U playlists; it
contains no channels, has no accounts and sends no telemetry.

The [Windows app](../windows/README.md) is in the same repository.

## Features

- M3U / extended M3U playlists from a web address or a file, several at once, refreshed automatically
- Categories, favourites (reorderable), recents, search, hidden channels and an Edit categories screen, separate Live TV, Movies & Series and Radio & Music sections, films resume where you stopped, channel numbers
- XMLTV guide (plain or gzip): automatic and manual channel matching, now/next, timeline guide, programme search
- AndroidX Media3 player with FFmpeg decoders: HLS, DASH, MPEG-TS, RTSP, RTMP, UDP/RTP, and common files
- Audio and subtitle tracks, external subtitles, aspect, speed, buffer size, automatic reconnection
- Phone/tablet interface with picture-in-picture and gestures; separate remote-only TV interface
- English and European Portuguese (Settings → Language); [add your language](TRANSLATING.md) with one file
- Encrypted playlist addresses, redacted local log, backup and restore

See [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md) for what has actually been tested, [docs/BUILD.md](docs/BUILD.md)
to build and install, and [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

## Remote control (live TV)

| Button | Does |
|---|---|
| OK | Show the banner; OK again opens the channel list |
| Left / Menu / Guide | Channel list (Left/Right there change category; hold OK on a channel for its menu) |
| Right | Playback options: picture, volume, audio, subtitles, speed |
| In a film: Left / Right, rewind / forward | Skip 10 seconds (options move to Down, the list opens with OK twice) |
| Up / Down, CH+ / CH- | Next / previous channel |
| 0-9 | Channel number |
| Play/Pause, Stop | As labelled |
| Back | Close what is open, then leave live TV |

In the TV guide: arrows move, OK watches the channel, holding OK shows the programme, CH+/- pages.

## Phone gestures (fullscreen)

Tap for controls. Swipe vertically on the left for brightness, on the right for volume, in the middle to change channel.

## License

GPL-3.0 (the FFmpeg decoder package is GPL). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
