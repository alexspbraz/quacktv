# What each app has

Linux support ends with desktop version 1.0.2.

"not for this platform" means it would make no sense there.
This table says what is built. What has been tested differs per app: see the [Windows](../windows/README.md),
[Linux](../linux/README.md) and [Android](../android/docs/COMPATIBILITY.md) notes.

## Playlists

| Feature | Windows | Linux | Android |
|---|---|---|---|
| Several M3U playlists, from an address or a file, refreshed automatically | yes | yes | yes |
| Play a single stream or video address without a playlist | yes | yes | yes |
| Xtream Codes login (server, username, password) | yes | yes | yes |
| Live TV, films (VOD) and radio kept apart | yes | yes | yes |
| Series grouped into shows, seasons and episodes | yes | yes | yes |
| Films and series as a poster grid, or a list | yes | yes | yes |
| Search, favourites, recently watched, hidden channels | yes | yes | yes |
| Put favourites in your own order | yes | yes | yes |
| Sort channels by name | yes | yes | yes |
| Continue watching list for unfinished films | yes | yes | yes |
| Hide, rename, merge and move categories; move single channels; undo | yes | yes | yes |
| Edit many categories in one go | yes | yes | yes |
| Select or unselect all listed categories | yes | yes | yes |

## TV guide

| Feature | Windows | Linux | Android |
|---|---|---|---|
| XMLTV guide, now and next, timeline, programme search | yes | yes | yes |
| Choose a channel's guide match by hand | yes | yes | yes |
| Guide time correction | yes | yes | yes |
| Compressed guides (`.gz`, `.xz`), up to five guides per playlist | yes | yes | yes |
| Programme reminders | while the app runs | while the app runs | yes (can be a little late while the device sleeps) |

## Playback

| Feature | Windows | Linux | Android |
|---|---|---|---|
| Audio and subtitle tracks, load a subtitle file | yes | yes | yes |
| Preferred audio and subtitle languages | yes | yes | yes |
| Subtitle size | yes | yes | yes |
| Picture shape: original, 16:9, 4:3, 21:9, stretch, zoom | yes | yes | yes |
| Speed, seek and resume for films, network buffer | yes | yes | yes |
| Automatic reconnect, with a switch to turn it off; given up after five tries if the stream keeps dying within two minutes | yes | yes | yes |
| A stream that never opens is reported as unreachable after one retry | yes | yes | yes |
| A live channel whose picture freezes while the sound goes on is loaded again | yes, with automatic reconnect on | not yet | yes, with automatic reconnect on |
| Reload channel button; choice of video surface | not yet | not yet | yes |
| Streams with a bad security certificate are refused | yes, can be switched off | yes, can be switched off | yes, always |
| Stream information over the picture (format, codecs, resolution, frame rate, dropped frames, buffer) | yes, with audio/video offset | yes, with audio/video offset | yes, with audio interruptions |
| Protected (DRM) channels are marked and explained | yes | yes | yes |
| Licensed protected playback, with your provider's license server (Widevine, PlayReady) | yes | not yet | yes, where the device has the system |
| Last channel: back to the one watched before | yes (L) | yes (L) | yes (playback options; the remote's last-channel button) |
| Sleep timer: 30, 60 or 90 minutes | yes | yes | yes |
| Small floating player | mini player | mini player | picture-in-picture (on a TV, off until switched on) |

## App

| Feature | Windows | Linux | Android |
|---|---|---|---|
| Dark and light themes, channel logos on or off | yes | yes | yes |
| English and Portuguese (Portugal), more by adding one file | yes | yes | yes |
| Start with the last channel | yes | yes | yes |
| Notice of a newer version (off until switched on) | yes | no (final version) | yes |
| Backup and restore, shared by all three apps | yes | yes | yes |
| Diagnostics and a log with passwords removed | yes | yes | yes |
| Keep on top, start in fullscreen | yes | yes | not for this platform |
| Remote control interface for TVs, touch gestures, background audio, audio passthrough, screen edge margin | not for this platform | not for this platform | yes |
| Choice of decoder | Direct3D, NVDEC or off; graphics card | automatic or off | device or FFmpeg first |
