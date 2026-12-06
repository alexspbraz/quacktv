<div align="center">

<img src=".github/images/icon.png" width="128" alt="QuackTV icon: a duck on a little TV">

# QuackTV

An IPTV player with a TV guide. You bring the playlist, the duck brings the guide.

[![Desktop download](https://img.shields.io/github/v/release/alexspbraz/quacktv?filter=desktop-v*&label=desktop&color=2563C9)](https://github.com/alexspbraz/quacktv/releases?q=desktop&expanded=true)
[![Android download](https://img.shields.io/github/v/release/alexspbraz/quacktv?filter=android-v*&label=android&color=2563C9)](https://github.com/alexspbraz/quacktv/releases?q=android&expanded=true)
[![Desktop: MIT license](https://img.shields.io/badge/desktop-MIT-FFD23F)](LICENSE)
[![Android: GPL-3.0 license](https://img.shields.io/badge/android-GPL--3.0-FFD23F)](android/LICENSE)
[![Support me on Ko-fi](https://img.shields.io/badge/Ko--fi-support%20me-FF5E5B?logo=kofi&logoColor=white)](https://ko-fi.com/alexquack)

<img src=".github/images/main.png" width="900" alt="QuackTV for Windows with channel groups, a channel list showing programme progress, video and programme details">

</div>

QuackTV is free, needs no account and sends no telemetry. It can tell you about a newer version if you switch that on, which asks GitHub once a day. It comes with no channels or content. It reads M3U playlists and Xtream Codes logins, shows a TV guide with programme reminders, and groups films and series with their posters. While something plays you can lay its stream information over the picture, go back to the last channel and set a sleep timer. A live channel whose picture freezes while the sound goes on is loaded again. A stream that cannot be reached says so, no ducking the question.

| Platform | Folder | State |
|---|---|---|
| Windows 10 and 11 | [`windows/`](windows/README.md) | ready, download from the [desktop releases](https://github.com/alexspbraz/quacktv/releases?q=desktop&expanded=true) |
| Android, Android TV and Google TV | [`android/`](android/README.md) | new, download from the [Android releases](https://github.com/alexspbraz/quacktv/releases?q=android&expanded=true) |
| Linux (Ubuntu, Debian, Fedora, Arch) | [`linux/`](linux/README.md) | ends with version 1.0.2, which gets no further fixes. Download from the [desktop releases](https://github.com/alexspbraz/quacktv/releases?q=desktop&expanded=true), [install notes](linux/README.md#install) |

## Where it waddles

| | Needs | Tried on | Doesn't run on |
|---|---|---|---|
| Windows | Windows 10 or 11, 64-bit (Intel or AMD) | Windows 11 | Windows 7 and 8.1, 32-bit Windows |
| Linux | 64-bit Intel or AMD, glibc 2.34 or newer, `libmpv.so.2` (mpv 0.35 or newer), X11 or XWayland | Ubuntu 26.04 and 24.04, Debian 13 and 12, Fedora 44, Arch, all under WSL | Ubuntu 22.04 and older, Debian 11 and older, 32-bit and ARM Linux |
| Android | Android 7.0 or newer; ARM or x86, 32-bit or 64-bit. Picture-in-picture needs 8.0 | emulators with 7.0, 8.0, 9 (TV) and 16; a tablet with 14 and a phone with 15, on earlier builds | Android 6 and older |

There is no version for macOS or iOS: this duck hasn't swum in that pond. "Tried on" lists where it has been run; other versions that meet the needs should work.

The Windows and Linux apps share their core code, which lives in [`shared/`](shared). The [feature table](docs/FEATURES.md) shows what each app has.

## Translations

Help the duck quack your language: adding one takes one file and no programming. See [translating the Windows and Linux apps](windows/docs/TRANSLATING.md) or [translating the Android app](android/TRANSLATING.md).

## Support

<div align="center">

### 🦆 Enjoying QuackTV? Toss the duck a tip

QuackTV is free, with no account, no telemetry and nothing locked.<br>
I build it in my own time. If it has earned a spot on your TV or desktop,<br>
a few breadcrumbs help me keep gobbling bugs and hatching features.

<a href="https://ko-fi.com/alexquack"><img src="https://ko-fi.com/img/githubbutton_sm.svg" height="36" alt="Support me on Ko-fi"></a>

Tips are optional and unlock nothing. A ⭐ on the repo or a bug report is quacktastic too.

</div>

## License

The desktop code is under the [MIT License](LICENSE). The Android app in `android/` is under [GPL-3.0](android/LICENSE), because the FFmpeg decoders it uses are GPL. See the third-party notices for [Windows](windows/THIRD-PARTY-NOTICES.md), [Linux](linux/THIRD-PARTY-NOTICES.md) and [Android](android/THIRD-PARTY-NOTICES.md).
