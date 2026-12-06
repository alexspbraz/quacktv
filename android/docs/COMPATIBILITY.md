# What has been tested

Dates: 2026-11-29 and 2026-11-30. Most of this was run on emulators (Android 16, x86_64: a TV image and a Pixel 7 image). The
real tablet and phone sections say what was run on hardware. No TV or TV box has been tried yet, and multicast and
audio passthrough are unproven.

## Playback (`PlaybackMatrixTest`, TV emulator)

| File / stream | Result | Video decoder | Audio decoder |
|---|---|---|---|
| HLS live | plays | device H.264 | device AAC |
| MP4 (H.264/AAC) | plays | device H.264 | device AAC |
| MPEG-TS (H.264/AAC) | plays | device H.264 | device AAC |
| MKV (HEVC/AC3 5.1) | plays | device HEVC | FFmpeg AC3 |
| MKV (H.264/E-AC3 5.1) | plays | device H.264 | FFmpeg E-AC3 |
| MKV (H.264/DTS 5.1) | plays | device H.264 | FFmpeg DTS |
| WebM (AV1/Opus) | plays | device AV1 (dav1d) | device Opus |
| WebM (VP9/Vorbis) | plays | device VP9 | device Vorbis |
| FLV (H.264/AAC) | plays | device H.264 | device AAC |
| MPEG-TS (MPEG-2/MP2) | plays | device MPEG-2 | FFmpeg |
| VOB (MPEG-2/AC3) | plays | device MPEG-2 | FFmpeg AC3 |
| AVI (MPEG-4/MP3) | plays | device MPEG-4 | device MP3 |
| UDP, raw transport stream (loopback) | plays | device H.264 | device AAC |
| RTP-wrapped transport stream (loopback) | plays | device H.264 | device AAC |
| WMV | does not play (no ASF support in Media3) | | |

"Device" means the emulator's decoder. A real box may differ, most likely for MPEG-2, MPEG-4, HEVC and AV1:
check **Settings → Diagnostics** on it.

Not tested at all: DASH from a local source, RTSP, RTMP, real multicast, external subtitle files, audio passthrough.

## Real tablet (Android 14, Qualcomm, arm64; debug build)

All 7 device tests pass. Local files were served through the debugging connection; UDP and RTP were loopback only.

- Every file in the table above plays except WMV; first frame 0.4 to 1.7 s.
- H.264, HEVC and VP9 use Qualcomm hardware decoders; AV1 uses the dav1d software decoder.
- MPEG-2 video is decoded in software by FFmpeg (the tablet has no MPEG-2 decoder).
- AC3, E-AC3, DTS and MP2 audio use FFmpeg.
- A public test playlist: unprotected channels play; DRM-protected ones show a message.
- 50,000 channel import 19 s; 504,000 programme guide import 55 s (peak heap 108 MB); channel search 0.1 s;
  programme search over the large guide 1.9 s (slow).
- Live playback of TVI: 154 MB PSS. Picture-in-picture starts on Home. Side-rail layout, channel list and guide checked.

## Real phone (Android 15, MediaTek, arm64; debug build)

All 7 device tests pass (UDP and RTP loopback only). Every file in the table above plays except WMV; first frame
0.3 to 1.2 s.

- H.264, HEVC, VP9, MPEG-2 and MPEG-4 use MediaTek hardware decoders; AV1 uses dav1d.
- AC3, E-AC3, DTS and MP2 audio use FFmpeg.
- A public test playlist: unprotected channels play; DRM-protected ones show a message.
- 50,000 channel import 14 s; 504,000 programme guide import 39 s; channel search 0.1 s; programme search 1.2 s.
- Live playback of TVI: 248 MB PSS. Portrait live screen and picture-in-picture checked.

Android 15 denies audio focus to an app with nothing on screen, so the playback test opens the app first.

## Sections, categories and icon (TV emulator)

Upgrading an install with data from the previous build kept it and sorted entries into the three sections. Tabs for
Movies & Series and Radio & Music appear only when they have visible content. Edit categories was driven by remote.
Entries are sorted by what the playlist says (`tvg-type`, `radio="true"`), then address, file type and category
name, so a playlist that says nothing can be sorted wrongly. Films have a seek bar and resume where they were left (`ResumeTest`).

## Language

English and European Portuguese. A unit test fails if on-screen text has no Portuguese entry. Settings and home
were looked at in Portuguese on the TV and phone emulators; other screens and error messages were not read on screen.

## DRM

Protected channels show a message unless you enter your provider's license server for the playlist. Licensed
playback was tried with public Widevine test streams on the phone and TV emulators, not on real devices or with a
commercial provider.

## Large data (debug build, TV emulator on a Ryzen 7 PC)

| | Measured |
|---|---|
| Import 50,000 channels | 20 to 32 s over two runs, peak heap 67 MB |
| Channel search / category query over 50,000 | about 100 ms |
| Import guide: 504,000 programmes, 128 MB XML (6 MB gzip) | 126 to 154 s, peak heap 40 MB |
| Programme search over that guide | 0.5 s |
| 200 Down presses held on a 50,000 channel list | focus moved exactly 200 rows |

The plan's 15 s import target was not met in this debug build and has not been measured on a TV box.

## Release build (TV emulator)

Cold start about 1.0 s; idle CPU 0% on Home; about 51 MB PSS while playing 720p HEVC (the emulator reports no
graphics memory, so a real device will show more). APK per CPU type: 15 to 20 MB; universal: 58 MB.

The signed 1.0.0 release APK was also run on the phone emulator: playlist and guide import, live HLS, HEVC with
5.1 AC3 audio opened from another app, settings, diagnostics and backup export.

## Older Android (emulators with 1 GB of memory, release build)

| System | Result |
|---|---|
| Android 7.0 phone | installs and starts; playlist and guide import; plain http and https streams play, including a Let's Encrypt server |
| Android 8.0 phone | https stream plays; picture-in-picture floats over the home screen |
| Android 9 TV | starts; remote interface works; public https streams play |

On the Android 7.0 phone, about 100 channel switches and 24 close-and-reopen cycles took the app from 74 MB to between
86 and 88 MB, where it stayed. With the test playlist and guide it used 1.1 MB of storage.

Android 6 and older can't run it: the current Compose libraries start at Android 7.0.

## Picture-in-picture and split screen (Android 16 phone emulator)

Picture-in-picture floats over other apps and returns to the screen you left. In split screen the video keeps playing
and the controls are drawn over it, so the channel list stays usable.

## Real public data

A public playlist of about 950 channels imported with its guide; 111 channels matched.

## Screens

Checked by hand on the emulators: remote-only add playlist, home, channel list, banner, number entry, zapping,
options, channel menu, TV guide, reconnect after killing the server; phone home, live (portrait and landscape),
fullscreen, picture-in-picture, guide, settings. Not checked: light theme, backup/restore,
subtitle loading, programme search dialog, manual guide mapping, background audio.

## Emulator network warning

The emulator's `10.0.2.2` route corrupted 3 of 4 downloads of the same file. Use `adb reverse` for tests.

## Version 1.0.0: stream properties, statistics and category buttons (Android 16 phone emulator, 2026-11-30)

With the release build: stream properties and the statistics overlay on an H.264 MP4, a refused address given up after
one retry, and Select all / Unselect all on three categories. Not tried on a TV with these, or on real hardware.

## Category editor and picture-in-picture on TV (Android 16 phone emulator, 2026-11-30)

Category search and ticking several were tried in portrait and, with the TV interface, in landscape. With the TV
interface, Home gave no picture-in-picture window with the setting off and one with it on. Not tried on a real TV; the
TV emulator used here has no picture-in-picture.

## Version 1.0.2 (emulator, 2026-12-06)

On the Android TV emulator, with a test stream whose picture stops while the sound goes on: the picture was loaded
again after about eight seconds, again after each later freeze, and given up after five reloads. A healthy stream was
not reloaded, and neither was one playing as background sound with the app on the home screen. The Reload channel
button (Right, then OK on a live channel) started the channel again and a new media session carried on. The video
surface choice drew the picture with both kinds, in a debug and a release build. Not tried: a freeze that happens after
the decoder has drawn the picture, channels with licensed playback, and any real TV or TV box.

## Version 1.0.1 (emulators, 2026-11-30)

On the Android 16 phone emulator: Last channel, the sleep timer (with its time shortened for the test), the update
notice (with a build numbered older than the release), and Stream information over an H.264 MP4. On the Android TV
emulator: the remote's last-channel key, the new playback options reached with the arrows, and the update dialog.
None of it was tried on real hardware.
