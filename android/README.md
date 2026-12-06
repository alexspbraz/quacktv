# QuackTV for Android

An IPTV player for Android phones, tablets, Android TV and Google TV. It plays your own M3U playlists; it
contains no channels, has no accounts and sends no telemetry. A check for new versions can be switched on in Settings;
it asks GitHub once a day and is off otherwise.

The [Windows](../windows/README.md) and [Linux](../linux/README.md) apps are in the same repository.

## Download

QuackTV needs Android 7.0 or newer, which includes Android TV 7 and later. Picture-in-picture needs Android 8.

Get the APK from the [Android releases](https://github.com/alexspbraz/quacktv/releases?q=android&expanded=true). The `universal` one works on any device; the others are smaller and each fits one processor type.

## Features

- M3U and extended M3U playlists from a web address or a file, several at once, refreshed automatically
- Categories you can hide, rename and move (single channels too), with a search box, tick boxes for choosing several, select all and unselect all, favourites (reorderable), recents, search, hidden channels, separate Live TV, Movies & Series and Radio & Music sections, films resume where you stopped, channel numbers
- Xtream Codes login (server, username, password) as well as M3U addresses and files
- Reminders from the guide: a notification shortly before the programme (a minute or two) and, with the app open, a prompt to watch it (televisions show only the prompt). Without the exact-alarm permission, a notification on a sleeping device can be late
- Series grouped into shows, seasons and episodes (from Xtream, or from names like `Show S01E02` in a playlist); films and series as a poster grid or a list
- XMLTV guides (plain, gzip or xz), up to five per playlist, the first one winning for a channel: automatic and manual channel matching, now/next, timeline guide, programme search
- AndroidX Media3 player with FFmpeg decoders: HLS, DASH, MPEG-TS, RTSP, RTMP, UDP/RTP, and common files
- Last channel and a sleep timer (30, 60 or 90 minutes) in the playback options
- Audio and subtitle tracks, preferred languages, external subtitles, picture shapes, speed, buffer size, automatic reconnection (a stream that never opens is retried once; one that keeps dying is given up after five tries; a live channel whose picture freezes while the sound goes on is loaded again), a Reload channel button, and a choice of video surface for devices whose picture sticks
- Stream information over the picture (format, codecs, resolution, frame rate, dropped frames, audio interruptions, buffer), switched on in the playback options
- Phone/tablet interface with picture-in-picture and gestures; separate remote-only TV interface. On a TV, picture-in-picture is off unless you switch it on in Settings
- English and European Portuguese (Settings → Language); [add your language](TRANSLATING.md) with one file
- Encrypted playlist addresses, redacted local log, backup and restore (the same file works with the Windows and Linux apps)

See [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md) for what has actually been tested, [docs/BUILD.md](docs/BUILD.md)
to build and install, and [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

## Protected channels

QuackTV can play DRM-protected channels only with the license your provider gives you. In the playlist's form, set **Protected channels (licensed playback)** to **Widevine** or **PlayReady** and enter the license server address and any headers it needs. They are stored encrypted and are not included in backups. QuackTV does not accept content keys and ignores keys and license addresses written in a playlist.

The device's own protection modules are used, so what works depends on the device: the same screen and **Settings, Diagnostics** show what yours has. PlayReady is found on some Android TV devices only. A device with software-level Widevine (L3) may be refused or limited by a provider. It has been tried with public Widevine test streams on emulators, not on real devices or with a commercial provider.

## Phones, tablets and TV boxes

QuackTV uses the device's own hardware video decoders, so it needs nothing specific to a graphics chip, whether Qualcomm Adreno, Arm Mali (in MediaTek, Exynos and Tensor chips), Samsung Xclipse or PowerVR. If a decoder can't handle a stream, it falls back to software. Real devices tried so far are one with a Qualcomm chip and one with a MediaTek chip; **Settings, Diagnostics** lists what yours can decode.

## Remote control (live TV)

| Button | Does |
|---|---|
| OK | Show the banner; OK again opens the channel list |
| Left / Menu / Guide | Channel list (Left/Right there change category; hold OK on a channel for its menu) |
| Right | Playback options: picture, volume, audio, subtitles, speed |
| In a film: Left / Right, rewind / forward | Skip 10 seconds (options move to Down, the list opens with OK twice) |
| Up / Down, CH+ / CH- | Next / previous channel |
| 0-9 | Channel number |
| Last channel (if the remote has it) | Back to the channel watched before |
| Play/Pause, Stop | As labelled |
| Back | Close what is open, then leave live TV |

In the TV guide: arrows move, OK watches the channel, holding OK shows the programme, CH+/- pages.

## Phone gestures (fullscreen)

Tap for controls. Swipe vertically on the left for brightness, on the right for volume, in the middle to change channel.

## License

GPL-3.0 (the FFmpeg decoder package is GPL). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
